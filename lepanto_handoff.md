# Lepanto skin maker: handoff for a new chat

Attach to the new chat: `lepanto_core.mjs` (the engine, no UI) and this file. Also attach the real original textures (see "Textures"), because they are NOT inside the core file.

## Goal for the new chat
1. Rebuild the UI: hide the built-in file list, better settings panel / tabs.
2. Add a mini 3D side-profile viewer of the ship with the skin applied, and live editing of where the character and stickers go.

## What the core does (`lepanto_core.mjs`)
`buildSkin(inputs, options, hooks) -> {filename: Uint8Array}` then `packZip(files, JSZip)`.
- `inputs`: `hull_pattern.png`, `deck_pattern.png`, `super_pattern.png`, `gun_pattern.png`, `character.png`, `character2.png` as ArrayBuffers. Any original texture name can be passed too, which overrides the built-in original.
- `options` (see `DEFAULTS`): `sat gam con` (grade), `hs ds ss` (hull/deck/superstructure tile scale), `iv` (ivory mix), `cu cd cs` (colours: underwater band, dark hull patches, dark superstructure areas), `targets {hull,super,guns}`, `deckPattern`, `clip`, `placements` (hull characters), `deckPlacements`.
- `hooks`: `status(msg,isError)`, `preview(kind,rgba,width)` for `'hull'` and `'super'`.
- Pipeline per sheet: decode original DXT1 -> classify regions by nearest LAB colour -> paint patterns through soft masks, keeping original detail with a high-pass luminance ratio -> stamp characters -> grade -> downscale 4096/2048/1024/512 -> DXT1 encode -> reuse the ORIGINAL 128-byte header -> write the same byte size as the original (the game crashed with converter headers).
- Smoke-tested in Node: DDS encode/decode roundtrip gives the exact original file size, about 43.8 dB PSNR.
- It uses browser APIs (canvas, Image, createImageBitmap), so it runs in a browser, not plain Node.

## Texture facts (all verified)
- Colour textures are `_a`: `.dd0` 4096, `.dd1` 2048, `.dd2` 1024, `.dds` 512 with 10 mips. All DXT1, 128-byte header. Replace ALL of them or only the waterline edge changes.
- Files: `ISB007_Lepanto_1945_a.*` (hull), `ISB007_Lepanto_1945_DeckHouse_a.*` (superstructure + decks), `IGM068_381mm_50_quad_OTTO_a.dd0/.dds` (main guns), `IGS014_152mm55_barrels_3_M1936_a.dds`, `IGS034_90mm50_barrels_2_M1939_a.dds`. Guns are shared with other ships.
- Header field at offset 32 = split parts (3 for hull/DeckHouse `.dds`, 1 for main-gun `.dds`). Copy the original header byte for byte.
- Install: copy into `bin/<build>/res_mods/content/gameplay/italy/ship/battleship/textures/` (guns: `.../italy/gun/main/textures/` and `.../gun/secondary/textures/`). Use the build folder the game really runs from. Redo after each client update.
- **Rainbow grid files**: the user installed grid test textures in `res_mods`. Never read originals from `res_mods`; extract with the WoWS Toolkit (Resource Unpacker > Packages). `decodeDXT1` throws if it sees one (mean colour spread > 80).
- The `_a_1` suffix on uploaded files is just the browser renaming duplicates; those are the real originals.

## Where things are (coordinates on the 4096 sheets)
Hull sheet (`ISB007_Lepanto_1945_a`), texture x small = bow, large = stern:
- Port (not mirrored): strip A stern y1827-2036 (thin, unused); C mid y2520-2739 (x from ~1150); F bow y3640-3958.
- Starboard (MIRRORED, flip characters): B stern y2168-2377 (unused); D mid y2862-3074 (x from ~1150); E bow y3205-3508.
- Region colours (RGB): hull plating (112,136,148)/(101,121,129); underwater band (79,76,60)/(94,91,77); dark decks (60,64,63); near-black (38,38,36).

DeckHouse sheet, cell grid is 512 wide x 256 tall; label `D-<column A..H><row 1..16>`:
- Red-stripe foredeck wedge: cells D-A6 to D-F11, polygon `DECKPOLY` in the core. It tapers toward the bow tip at x about 2775. The forward turret and barrels cover x about 0-1100, so free deck is columns C-E.
- In the top-down view: bow at the right, texture x runs toward the bow, and texture y is flipped top-to-bottom. So an unmirrored character uses `flip=true, rotation=180`. Other orientations: `true,0` (turned end for end), `true,90` or `true,270` (across the deck).
- Big wooden deck: top right of the sheet; small round wooden platform below it. Both are in `DECKS`.
- A second small red/white diagonal stripe patch sits at the right edge (x about 3440-3860, y from about 2780). Not yet used; unknown which part of the ship it is.

## Known weak spots to improve
- Region detection is by colour, not UV. A real UV-to-3D mapping would remove the guesswork.
- Polygons in `DECKS` are rough outlines; edges can leave thin strips of the old paint.
- The deck character's placement, size and head direction were estimated, never seen in game.
- Masks use blur+threshold instead of the Python script's median filter. DXT1 encoder is a simple bounding-box fit.
- Memory: a full build holds several 4096x4096 buffers; needs a desktop browser.

## The viewer ambition: suggested approach
1. **Get the ship mesh.** The Lepanto model (`ISB007_Lepanto_1945`) has to be exported with its UVs, for example as glTF/OBJ. Check whether the WoWS Toolkit or a community model converter can do this; I have not verified a specific tool. If the user has a Blender UV layout export from earlier work, that also helps. Without UVs a real preview is not possible; a rough fallback is projecting flat side/top images.
2. **Three.js viewer** with orbit camera and a side-profile preset. Use the sheets as textures with `flipY` set correctly (the deck sheet is shown flipped top-to-bottom from above).
3. **Fast re-composition.** The current build runs for several seconds. For live editing, do the slow work once (classification, masks, tiled patterns) and cache it. Keep a low-res working copy (1024) for the viewer, and re-stamp only the characters/stickers when they move; do the full 4096 + DXT1 export only when saving.
4. **Edit by dragging.** Raycast to the mesh, read the UV at the hit, convert it to texture pixels, and write that into the placement list (name, x, y, height, flip, rotation). The core already takes this list, so the viewer only needs to produce the numbers.
5. **Stickers**: generalise `deckPlacements` into a list of layers `{sheet, image, x, y, height, rotation, flip, clipPolygon}`.

## Constraints from the Claude artifact environment
- Published pages can't call external sites; only scripts from cdnjs/jsdelivr/tailwind CDN/jquery are allowed (pin exact versions).
- Page size is limited to 16 MB, so the big original textures must be stored as artifact **assets** (`assets` capability, `/_blob/<id>`; 20 MB per file) or uploaded by the user each time. The current page loads them as lossless WebP/PNG from the asset store; those ids belong to the OLD artifact, so a new artifact needs them re-uploaded.
- Saving files uses the `downloads` capability, and only a ZIP was allowed (`.dd0` is not an allowed type).
- The textures are Wargaming's, so keep the tool private.
