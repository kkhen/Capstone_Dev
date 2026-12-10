# PLMUN AR Indoor Navigation — Session Context Handoff

**Purpose:** Portable background for a new AI model/agent continuing Khen's capstone work. This is a curated handoff, not a raw transcript or a claim that the dated repository state is still current.

**Prepared:** 2026-12-09 (Asia/Singapore)  
**Primary project:** `C:\Others\Unity\Projects\Capstone (base)`  
**Separate documentation website:** `C:\Others\Capstone\Capstone_web` (repository root: `C:\Others\Capstone`)  
**Vercel site:** https://plmun-ar-capstone.vercel.app/

## Instructions for the next model

- Read this handoff and, if available, the Unity Brain notes listed under “Source notes” before acting. Treat the Brain notes as persistent decisions, not a live mirror of Git.
- This is Khen's **personal Unity capstone**, not AWB/Odoo work. Cursor is Khen's primary coding agent; Codex is backup/review.
- Khen handles branch changes, commits, pushes, merges, and Vercel publication unless he explicitly delegates them. Preserve uncommitted work.
- Always verify the actual repository root, branch, HEAD, working tree, Unity editor state, and current files before development. Branch/commit details below are dated checkpoints only.
- Implement only the requested scope. Khen generally prefers an actionable proposal, then implementation when requested. When he explicitly says “do it”, that authorizes the described change; do not ask him to repeat permission. When he is stressed, avoid repetitive or redundant questions and explain any unavoidable uncertainty plainly.
- No Unity/device test result should be claimed unless it was run. Desktop/code review does not establish Android field accuracy.
- Keep AWB and capstone notes separate. Never include credentials or private connection details in handoffs.

## Project identity and research

**Capstone title:** “DEVELOPMENT OF A MARKER-BASED AUGMENTED REALITY MOBILE APPLICATION FOR INDOOR NAVIGATION AND ROUTE GUIDANCE WITH IMAGE TRACKING AND AR FOUNDATION”

The application is intended to help students, staff, and visitors find selected rooms and facilities inside the Pamantasan ng Lungsod ng Muntinlupa (PLMUN) main building. The research team is Khen John Vince C. Lamela, John Wilbert B. Basilan, and Alexis A. Carlos, BSIT 4T, College of Information Technology and Computer Studies (CITCS).

## Actual mobile stack and system boundaries

| Component | Use |
|---|---|
| Unity 6000.6.0f1, C# | Android app, scene, prefabs, UI, and runtime logic |
| AR Foundation 6.6.2, ARCore XR Plugin 6.6.2, XR Plugin Management 4.7.0 | Android camera/image tracking and AR anchors |
| `XRReferenceImageLibrary`, `ARTrackedImageManager` | Recognize printed image-marker patterns (QR-looking images); these are image tracking targets, not ZXing-decoded payloads |
| AI Navigation 2.0.14, `NavMeshSurface`, `NavMesh.CalculatePath` | Floor walkability and route calculation |
| `LineRenderer` | Route display in AR and minimap |
| Dedicated top-down camera + `RenderTexture` | Live floor minimap view |
| uGUI + TextMesh Pro | Selection, search suggestions, dialogs, labels, and privacy UI |
| IL2CPP, ARM64, Android SDK/NDK | Android package/build |

Project settings recorded in the architecture note: minimum Android API 26; version was 0.1.0 there. Verify the final APK's actual version/build settings rather than assuming these are current. Compatible Android hardware and Google Play Services for AR are required.

**No generic account system:** the app is intended for public use; it has no username/password login or distinct user roles. Do not describe the application as having account-based authentication, authorization, audit logging, or server-side sessions unless implementation is added and verified. Security questionnaire items may be N/A or require careful system-specific wording; do not imply controls that do not exist.

**No backend/database is needed for the current mobile app or the approved documentation site.** Floor data, image references, prefabs, targets, and routing are authored in Unity assets and used on-device.

## Core runtime flow and design decisions

1. Users may choose or type a room **before scanning a floor marker**. Prefix suggestions show applicable room names/floors. Selecting a room opens a choice to preview the map or scan the corresponding floor marker for AR guidance.
2. Map preview is usable without camera access or marker scanning. AR guidance requires camera permission and the corresponding marker/floor placement.
3. The registered marker's **visual image pattern** and tracked pose identify/position the floor. The selected destination comes from the app's room selection. ZXing was considered but not implemented; the project uses `XRReferenceImageLibrary` and AR Foundation.
4. A successful marker scan should place the floor environment once. Users may select multiple destinations during the same floor session; the intended behavior is not “one scan per target.” Re-scan is used when the user needs to establish/re-establish floor placement, not as a prerequisite for every destination.
5. Indoor Navigation computes a route on the placed floor's baked NavMesh. A `LineRenderer` shows it, and walls can occlude the line. The minimap mirrors route/user position. Current intended scope is single-floor navigation; the app does not route between floors automatically.
6. Users still need to follow building signs and use common sense. The map/AR route is guidance, not a substitute for official directions.

The destination catalog is built from prefab-authored `NavigationTarget` objects. Local transforms define destination positions. `RoomChoice` retains floor identity, searchable/display name, local position, and target hierarchy path. Floor assets and the scene map image references to prefabs/origin transforms.

## Floor markers, prefabs, and known constraints

- There are floor environment prefabs for the 2nd, 3rd, 4th, and 5th floors; corresponding marker images live under `Assets/ImageTracking` in the Unity repo. Khen created/edited the floor layouts and room names. Keep a requested floor's marker mapping and prefab identity intact when editing it.
- The 3rd-floor prefab was at times copied from the 2nd-floor layout while retaining its own hierarchy and marker association. The 5th-floor prefab was requested to copy the 3rd-floor layout while continuing to use `QR_5`; Khen handles actual room names. Do not infer that all floor geometry/content is final.
- QR_3, QR_4, and QR_5 were found to have matching/indistinguishable printed patterns in a dated inspection. This prevents reliable independent recognition from image pattern alone. The system was adjusted to use room/floor selection to disambiguate in its current workflow. If distinct automatic floor identification is needed, use distinct printed patterns and update/test the library. Do not silently request reprinting or change QR payloads.
- Marker physical size, orientation, placement, and authored prefab origin must correspond. A new QR payload creates a different visual pattern. Multiple independently positioned origins per floor were deferred.
- There is a fifth-floor authored orientation difference. A prior attempt at pose/orientation adjustment made the spawned origin visibly rotated and was reported worse; do not reapply speculative rotation/Euler changes without reproducing and validating them.
- `ARAnchorManager.TryAddAnchorAsync` accepts the tracked world pose. The floor placement code compensates for the prefab origin's local position/rotation. `LevelAnchoredFloor` holds the captured upright heading and can refresh NavMesh registration. These details are from the dated architecture note; verify the checked-out source before changing.

## Long-running AR alignment issue: preserve the full history

The most persistent physical-world issue was progressive lateral wall drift in distant parts of a floor. Khen observed a “ladder” effect: walls close to the marker were aligned, but alignment progressively shifted toward the right farther along the corridor/rooms. There was also a separate LineRenderer height-rise issue as users walked. Khen later clarified that the 2nd floor drops down one stair/step after the Stock Room/Elevator area and farther targets/walls sit past that level change; this is a plausible contributing factor to NavMesh/path height, but it was not proven as the cause.

The symptoms reportedly became more apparent after introducing AR anchoring. Several attempted/considered pose or rotation changes worsened first-scan rotation in at least one test. Later, a performance-related change was reported by Khen to make wall alignment “WAY better,” though residual drift remained. A later proposal intended to address drift/line height was reported to make the problem worse. Another branch/change had a LineRenderer height problem. An “aligned” extra UI feature was explicitly removed at Khen's request. Do not say the issue is solved or attribute it conclusively to one cause based only on this history.

Known observations and practical boundary:

- Some near-marker rooms (e.g. 218, 220–224) appeared consistent; farther areas beyond Stock Room/Elevator, including CL1, Speech Lab, and ICT targets, became inconsistent.
- Initially the user emphasized lateral wall alignment, not only wall length; walls appeared to intrude into the real hallway. Farther walls sometimes seemed shifted even before a long walk, while a ladder-like progressive shift was also seen while approaching farther rooms. Exact contribution of initial registration, camera tracking drift, prefab geometry, floor step, and NavMesh height remains unverified.
- The world is not perfectly flat. A baked NavMesh or horizontal route projection cannot by itself correct a misregistered physical floor plane or encode an unmodeled vertical step.
- Prefab edit/bake/coordinate changes must be verified in the actual prefab instance/build and phone. A visible origin cube does not prove every wall's transform relationship or current Android build has updated.
- Do not “pre-move” all walls to compensate for a tracking error: that could make other areas/floors worse. First identify which checked-in version and field behavior are being discussed, then propose a bounded, reversible fix and test near/far, after turning/walking, and across the floor step.
- If the symptom reappears, treat measurement and reproduction as part of the fix; don't promise perfect alignment from code inspection alone. Preserve Khen's trust by explaining known limitations without making him repeat the same observations.

Relevant scripts noted in the architecture record: `IndoorNavigation.cs`, `LevelAnchoredFloor.cs`, `QrFloorRouting.cs`, `QrScanSelection.cs`, `QrScanGuide.cs`, `ScanStabilityTimer.cs`, `FloorPoseDiagnostics.cs`, and `RefreshCadence.cs` (verify current files and branch; historical branch/status was volatile).

## Minimap and floor-plan authoring

- Minimap presentation is a separate editable copy under `Assets/Prefabs/Minimaps`, not the live AR floor prefab. This was intentional: Khen wants to clean up/straighten the visual map without changing actual AR walls. Edits to a minimap do not automatically alter the floor prefab, and floor-prefab edits do not automatically update a duplicate minimap.
- The minimap uses the floor-local coordinate mapping for player and route. Compact mode follows position; expanded mode supports viewing a larger map, pan/zoom/recenter, and destination preview. Current map visual is rotated for a landscape/top-down feel, with readable labels.
- Each destination/room label should match its corresponding target. Hallway and confirmed known-hazard labels can be added. Simplifying/aligning **minimap-only** wall geometry is acceptable; preserve accurate target location/name mapping.
- An Inspector action (“Refresh map from current floor”) has been used to deliberately regenerate map data. Renaming/moving a target can invalidate a hierarchy-path-linked minimap annotation. A recorded fifth-floor mismatch was between `Targets/CR - 5th Floor` and a minimap reference to `Targets/Room 314`; check/fix when relevant rather than assume solved.
- User preferred minimap-only room labels. Do not add floating AR labels without asking.

## UI, privacy, camera controls, and safety

- Visual language uses PLMUN/CITCS maroon/gold/white/cream; app colors recorded as maroon `#701C32`, gold `#D6AF50`, cream `#FCFAF6`. The mobile app UI was redesigned while preserving existing navigation behavior.
- Other requested UI enhancements over time: keyboard-aware layout so the room input stays visible above Android keyboard; space reserved for future minimap; rounded borders and cleaner alignments; room prefix suggestions such as typing `CR`; floor-aware chooser and preview.
- Privacy/Safety work gates camera/AR behind a notice and Android permission. Map-only navigation remains possible. Camera-related AR suspends on focus loss/backgrounding and stops in map-only mode. The notice acknowledgement version is retained in `PlayerPrefs`.
- Google Play Services for AR has its own data handling; do not claim the app controls or fully describes Google service data practices. The website includes an external ARCore data handling link.
- Hazard warnings are based on manually authored, known hazards near the route; they are **not** live obstacle detection, hazard classification, emergency routing, or guaranteed safety. Recorded defaults: 3 m warning distance, 1.25 m route proximity, and 0.75 m exit buffer. Confirm current serialized values/code before quoting them as active.
- Safety introduction and operating limits should emphasize posted signs, real surroundings, accessibility needs, and staff guidance. Avoid claims that this app guarantees safe routes.

## Performance work and evaluation

Historical performance work included cadence throttling and dirty-state checks for route recomputation, movement thresholds, reusable NavMesh corner buffers, reduced idle keyboard/search work, reuse of suggestions/room names, minimap refresh around 15 Hz and pause while keyboard layout is active, and skipping hazard work on floors without hazards. The dated architecture note describes warmed room-prefix checks with zero managed allocations over 10,000 CR queries, and some C# compilation/regression checks using installed assemblies/simulated Unity or Android services. These are not proof of final device performance.

Evaluation:

- The project uses the ISO/IEC 25010:2023 evaluation instruments for actual users and IT experts, plus HARUS (Handheld Augmented Reality Usability Scale) for users, with the seven-point response scale Khen specified.
- HARUS is intended for participants who actually use/try the AR application; it is a usability questionnaire, not a substitute for the software-quality instrument.
- Security is a difficult fit because the app has no logins, differentiated roles, personal accounts, or backend database. Khen decided to flag non-applicable original items as N/A. Any remaining item about privacy/data handling must be worded and scored only against implemented behavior; don't suggest login/roles/audit logging exist.
- No measured evaluation results should be invented. Distinguish planned instrument, actual respondents, analyzed result, and observed app behavior.

## Documentation website and APK distribution

The website is a separate project, not part of the Unity app. Khen initially asked about React frontend/Python backend and later clarified the desired design: model the Unity documentation site's centered documentation layout; title the institution PLMUN (not PLM); make the desktop content somewhat wider; include real Android mobile captures for each major function; explain QR use, room selection, map, route guidance, app stack, and intended use. Do not reuse the app's CITCS-branded mobile screen layout as the website design.

Final approved implementation recorded in the website Brain note:

- Static **HTML, CSS, and vanilla JavaScript**, served as a static Vercel site. React/Vite/TypeScript/Markdown was tried during an iteration but Khen chose the earlier static implementation. Python is used only to serve the local preview. There is no backend/database requirement for the approved site.
- Preserve the current root URL because existing website QR links point there; preserve article fragment URLs. `download.html` has a dedicated download page and Vercel clean URLs expose `/download`.
- Unity Docs-inspired layout, with PLMUN-CITCS logo and maroon/gold/cream palette; project title/authors/team; featured Android banner; five guide cards; searchable guide, side navigation, FAQs, mobile menu, and screenshot viewer.
- Eight real Android captures/stills were used for the gallery (home, room dropdown, Room 222 chooser, expanded Room 202 map, scan guide, printed-marker test, live route, recorded hallway route to Room 221). A floor-model diagram is marked as an illustration. Typed-prefix and Privacy/Safety screenshots were still pending.
- Vercel site: https://plmun-ar-capstone.vercel.app/ . Khen handles website Git and deployment.

### APK status and last discussion

The APK had **not** been confirmed as the final public release in the last verified website checkpoint. The site download must remain clearly pending/disabled until Khen identifies the final artifact and confirms metadata. A candidate `Caps.apk` was previously noted in the Unity project root, but its release status needs verification; do not publish it just because it exists.

Khen asked how to publish an APK. The answer recommended attaching a tested APK to a GitHub Release (tag/version, release notes, APK asset), then adding a website “Download Android app” button linking to that asset. This keeps binaries out of every website deployment and versions the downloads. A static Vercel `public/` file is an alternative for small files; Vercel Hobby deployment source upload limit was cited as 100 MB. Public visitors need a publicly accessible asset/repository. Android may warn about installing an APK downloaded outside Play Store. No release was created and no website code changed from that advice.

Before publishing, verify that it is the final signed APK, the package ID/version/build, supported Android/device requirements, install/update behavior, file size, release notes/date, and checksum if useful. Keep signing keystore and secrets private. Do not invent release status or claim Play Store availability.

## Research-paper revision history

Khen supplied an older Chapter 1–3 PDF and requested accurate revisions based on the implemented system, using `output/Chapters-1-3-Sample-Revision.txt`. The first sample was considered too short; Khen requested roughly 60–70+ pages and IEEE references, but then clarified an essential constraint: **extend the original revised paper in place**, rather than write a wholly new Chapter 1–3. Preserve the original organization/content where possible; make only necessary corrections and expansions grounded in the actual system. He supplied a conceptual-framework template and asked that its Evaluation/Feedback loop be represented. Diagrams/tables could be provided as templates for him to reproduce. Never pad with unrelated material or fabricated citations/results.

Files present in `output/` at the last check:

- `Chapters-1-3-Sample-Revision.txt`
- `PLMUN-Capstone-Chapters-1-3-Revised.docx/.pdf` (first sample revision)
- `PLMUN-Capstone-Chapters-1-3-Expanded.docx/.pdf` (a separate standalone expansion that Khen said was not the requested result)
- `PLMUN-Capstone-Chapters-1-3-Extended.docx/.pdf` (the later intended in-place extension, recorded as 61 pages)

Treat the “Extended” artifact as the closest match to Khen's corrected scope, but do not assume it is accepted/final. Do not delete the other files unless Khen asks. Paper work was deferred in the last saved website checkpoint.

## Git/checkpoint history — broad strokes only

The user uses GitHub for rollback and branches. Over the development period, branches included `capstone-initial`, `capstone/development`, `capstone/base`, `capstone/finalFeatures`, and a later `capstone/climax`; branch names and commits changed repeatedly while the user tested versions. Changes were sometimes stashed, selectively patched, or tested on branches without particular features (e.g. scan guide / AR anchor). Khen experienced checkout conflicts from modified and untracked Unity scene/scripts and asked about what stash, commit, restore, clean, merge, and branch ancestry mean.

Important working rule: none of those names/commit counts are reliable as of now. Last saved verification (2026-12-06): Unity repo on `capstone/climax`, HEAD `f10e2cf` (“Occluded Walls”), clean. Website repo on `main`, HEAD `3f06183` (“Updated Capstone Web”) with `Capstone_web/README.md` modified and raw `mobile/` untracked. These are dated snapshots, not live status. Check before answering status or doing work.

## Source notes and evidence trail

Persistent notes on Khen's machine (readable when available):

- `C:\Others\AWB\Obsidian Vault\Brain\AI\Projects\Unity\Current.md`
- `C:\Others\AWB\Obsidian Vault\Brain\AI\Unity\PLMUN Capstone Architecture.md`
- `C:\Others\AWB\Obsidian Vault\Brain\AI\Projects\Unity\PLMUN Documentation Website.md`
- `C:\Others\AWB\Obsidian Vault\Brain\AI\Projects\Unity\Room Suggestions.md`
- Daily records such as `AI\Daily\2026-12-06.md` and `AI\Daily\2026-12-07.md`

The Unity project also had a December 5 `Library/WebsiteHandoff` with README and linked evidence. `Library` is generated/ignored; do not assume it exists in a fresh checkout. Unity code/assets were historically traced to `Assets/Scenes/SampleScene.unity`, `Assets/Prefabs`, `Assets/ImageTracking/ReferenceImageLibrary.asset`, `Packages/manifest.json`, `ProjectSettings`, and the scripts named above.

## Recommended first steps for the next agent

1. Read this handoff, `Current.md`, the architecture note, and the website task note.
2. Ask which working copy/project the user wants to continue only if the request does not make it clear. The Unity app and website are different Git repositories.
3. Verify branch/status before making edits; the last verified checkpoints are dated and may be stale.
4. If working on the site, first settle whether Khen has selected the final APK. Without that, do not activate a download link or publish an artifact.
5. If working on Unity alignment, inspect the current `LevelAnchoredFloor`, image tracking setup, prefab transforms, NavMesh, line renderer, and current APK before proposing edits. Separate proven facts from hypotheses and arrange device reproduction for any claimed fix.
6. If resuming the paper, open the original source and `output/PLMUN-Capstone-Chapters-1-3-Extended.docx` and follow Khen's in-place extension requirement. Do not restart the paper from scratch.

---

**End of handoff.** This file can be uploaded to another model or added to its project context. It preserves the major architecture and decisions, but does not transfer the original chat, Unity Editor session, MCP connection, uncommitted repository state, or approval to publish/commit/deploy.
