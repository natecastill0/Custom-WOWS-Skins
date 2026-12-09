# World of Skins

Windows desktop app that generates camouflage skins for World of Warships, previews them on a 3D hull, and installs them as client-side mods.

![Studio page with the 3D preview](docs/studio.png)

The screenshot is captured by the smoke test on a build machine without a graphics adapter.

## Features

- Eight pattern generators: dazzle, splinter, disruptive, bands, tiger, digital, hex, solid
- Thirteen built-in palettes and a color picker for each of the four colors
- Scale, rotation, detail, distortion, edge softness, and seed controls
- Weathering layers: hull plating, grime, rust, fade
- Skins of several textures: the hull, the superstructure, and the guns of a ship each keep their own areas, stamps, and path in the game. The generated pattern and the colour grade are shared.
- Fill by colour area: each area of a source texture takes the generated pattern, a pattern image, a single colour, or stays as it is. Panel lines and weathering of the texture show through a fill.
- Areas by the parts of the ship: with a loaded model, the areas of a texture are the hull sides, the underwater hull, the decks, the superstructure, and the guns and equipment, read from the model's geometry. A pattern for the hull paint stays off a deck of the same colour.
- Pattern images: images that repeat over an area, each with a size and a mix toward a colour.
- Image on a part of a texture: an area over the whole texture, or a rectangle drawn in the Texture view, takes an image fitted to it, a repeated pattern image, or a single colour. The fill replaces the texture in the area or keeps its panel lines.
- Stamps: images such as an emblem or a character, in any number. Each image can be placed any number of times, on any texture of the skin. A stamp has position, size, rotation, and mirror controls, by pixel values, by dragging in the Texture view, or by dragging on the ship in 3D. A white background is cut away. With a ship model loaded, a stamp is cut off at the border of the part of the ship under its centre.
- Stamp editing: a click selects the stamp under the pointer, and only the selected stamp moves. Corner handles size it and a round handle turns it. Stamps can be locked, hidden, named, duplicated, moved in the drawing order, and moved to another texture. Undo and redo cover every change to the stamps.
- Texture view with a pixel grid, a numbered outline for each stamp, and handles on the selected stamp
- Colour grade of every finished texture: saturation, gamma, contrast
- Files by drag and drop: textures, a model, pattern images, stamp images, folders, and ZIP archives are sorted by their file names
- Checks on added files: a coloured test grid in place of a game texture is refused, and textures taken from `res_mods` are reported
- Ship profile for the Italian battleship Lepanto: named areas, deck outlines, a cover for the red and white marking stripes, preset stamp placements, and a default colour grade
- 3D preview with orbit, zoom, pan, and turntable, rendered with Direct3D 11: physically based shading, sun shadows, ambient occlusion, bloom, filmic tone mapping. Every texture of the skin shows on its part of the model.
- Two scenes for the 3D preview: open space with a plain backdrop, even light, and the whole hull down to the keel, or the sea with an animated ocean, ship reflections, and a procedural sky
- Camera positions for the 3D preview (side, top, bow, stern), a shadow and a grid of 10 and 50 metre cells below the ship, and a slider for the direction of the light
- **Show skin** switch above the preview: turn it off to see the ship without the skin
- Four built-in hulls (destroyer, cruiser, battleship, carrier)
- Import of ship textures (DDS, PNG, JPEG, BMP, TIFF). DDS files in BC1, BC3, BC7, and uncompressed BGRA are read.
- Gloss, metal, and depth of painted areas: changed copies of the gloss and metal map (`_mg`) and the normal map (`_n`) of the game next to a color texture, with the header, format, size, and mip count of each original. The 3D preview shows them.
- Import of a ship model (binary glTF `.glb` or Wavefront OBJ) to preview the skin on the ship's own geometry and UV layout. GLB files keep their base colour, normal, and metallic-roughness textures. The armour model of a ship export starts hidden.
- Mesh list for GLB models: every mesh with its name, node path, triangle count, material, and texture size; flags for the armour model, meshes without a texture, levels of detail, duplicates, and overlapping meshes; show and hide per mesh or in bulk; select in the list or by a click on the ship; views of the preview with a colour per mesh and with the triangles as lines; a copy of the model file without the hidden meshes
- Textures of the model: every color texture of a loaded GLB model, the hull and each gun, radar, and fitting, marked **Added** or **Missing**. A row tints the meshes that show its texture. **Add missing from folder** adds the color textures the skin lacks from a folder of unpacked game files. The paint of each texture, or of several ticked textures at once, takes a pattern image, the generated pattern, a single color, or the original.
- Models folder: every `.glb` file in the folder is listed in Studio. The model whose file name fits an added texture is loaded with it.
- Ship model mods (experimental, not checked in the game): opens a ship mod folder the game extracted, hides parts of the ship, adds parts from `.glb` or `.obj` files, and writes the `.visual`, `.geometry`, `.mfm`, and texture files of the mod, with the files of the game kept for a restore. A 3D preview shows the ship with the hidden parts taken out and the part files in place before anything is written.
- Build to the game's `res_mods` folder, to a ZIP file, or to a folder, with a progress bar that names the texture being built, a log, and a list of the files written
- Export of one texture to DDS (BC1, BC3, uncompressed BGRA, with mipmaps) or PNG
- Detection of the Steam install, the current build folder, and its `res_mods` folder
- Extraction of the model files (`.geometry`) of every ship from the packages of the installed game into a folder (not checked on an installed game)
- Install and removal of skins, with a backup of any file that is replaced
- Skin library stored as `.wosskin` JSON files
- App theme choices: World of Skins (dark, with brass and cyan accents and the fonts Roboto and Roboto Condensed; the default), Windows (system), Windows light, and Windows dark. The Windows choices use the WPF Fluent theme and the Windows accent color.

## Download

Download `WorldOfSkins.exe` from the [releases page](https://github.com/natecastill0/Custom-WOWS-Skins/releases). The executable is self-contained and not signed; Windows SmartScreen shows a warning on first start.

## Requirements

- Windows 10 version 1809 or later. The Mica backdrop of the Windows themes, and the rounded corners and the edge color of the window in the World of Skins theme, require Windows 11.
- A graphics adapter with Direct3D 11 support for the 3D preview. Without one, the preview runs on the Windows software rasterizer at reduced resolution.
- .NET 10 SDK to build. The published executable is self-contained.

## Build

```
dotnet build
dotnet test
```

Run from source on Windows:

```
dotnet run --project src/WorldOfSkins.App
```

Publish a single executable:

```
dotnet publish src/WorldOfSkins.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish/win-x64
```

The app project sets `EnableWindowsTargeting`, so the build and publish commands also run on macOS and Linux. The app itself runs only on Windows.

## Usage

Studio has four steps: **Files**, **Look**, **Placement**, and **Build**. **Next** and **Back** below the preview move between them, and the step names above the options open a step directly.

### Generate a pattern

1. Open **Studio** and go to **Look**.
2. Under **Generated pattern**, pick a pattern and a palette, and adjust the shape and weathering sliders. **Randomize** picks a pattern, palette, and seed.
3. Go to **Build**. **Export one image** writes a DDS or PNG file.

### Skin a ship

1. Extract the ship's colour textures (`_a`) from the game files with an unpacker: the hull, the deckhouse, and the guns. Keep the `.dd0`, `.dd1`, `.dd2`, and `.dds` files of each texture together in one folder. The `.dds` file alone is the smallest size of the texture.
   The colour texture of a ship carries the ship's name and lies in the ship's own folder, such as `ASB017_Montana_a` in `content/gameplay/usa/ship/battleship/textures`. The files named `<ship>_camo_01` in `content/gameplay/common/camouflage/textures` are the colour masks of camouflages, not paint: the game reads their red, green, and blue as the places of a camouflage's colours.
2. **Files**: drop the folder on the window, or select **Add files** or **Add folder**. Files are sorted by their names:

   | File | Use |
   |---|---|
   | `_a.dd0`, `_a.dd1`, `_a.dd2`, `_a.dds`, or an image ending in `_a` | Texture of the skin. The largest file of a group is read. |
   | `_n`, `_mg`, `_ao` textures | Left out. They are not changed by a skin. |
   | `_camo_01` and other camouflage masks (`.dds`, `.dd0`, `.dd1`, `.dd2`) | Refused. The message names the colour texture to unpack instead and its folder. |
   | `.glb`, `.obj` | Ship model for the 3D preview |
   | Image with `pattern` in its name | Pattern image. `hull_pattern.png` goes to the pattern image whose name starts with Hull. |
   | Other image | Stamp image |
   | `.zip` | Unpacked into `Documents\World of Skins\Imports`, then sorted as above |
   | `.wosskin` | Opened as a saved skin |

3. **Look**: pick the texture to edit in the list above the preview. Each colour area of the texture has a fill: **Keep the original**, **Generated pattern**, **Single color**, or one of the pattern images. An area without a name of its own is called by its colour, such as **Gray blue** or **Dark red**; the line below the name gives its share of the texture and the hex value. Sizes and colour mixes of the pattern images are under **Pattern images**. **Color grade** applies to every texture.
   With a loaded model that shows the texture, the areas follow the parts of the ship: **Hull sides**, **Underwater hull**, **Decks**, **Superstructure**, and **Guns and equipment**. The paint of the hull sides, the superstructure, and the guns takes the pattern; decks and the underwater hull keep the original. A second colour on a part is an area of its own, such as **Hull sides: dark red**. A note above **Fill by area** says where the areas come from. **Find the areas by color instead** and **Take the areas from the model** switch between the two and set the fills again. Areas changed by hand, and the areas of a saved skin, stay as they are when a model is loaded or removed. See [Areas and ship parts](#areas-and-ship-parts).
   To put an image on the whole texture or on a part of it, see [Image on a part of a texture](#image-on-a-part-of-a-texture).
4. **Placement**: select **Add** beside **Stamp images**, then **Place** under an image to put a stamp of it on the texture being edited. The list **Stamps on this texture** has a row for each stamp and shows the controls of the selected stamp only; a click on a row selects its stamp. Switch the preview to **Texture** and click a stamp to select it; drag it to move it, drag a corner to size it, drag the round handle above it to turn it. A click beside the stamps, or Escape, clears the selection, and nothing moves until a stamp is selected again. In 3D, hold Shift and drag a stamp on the ship, or turn on **Move stamps by dragging them on the ship in 3D**. The sliders and pixel boxes of each stamp do the same by numbers. Clear **Keep on one part of the ship** to let a stamp run over neighbouring parts.
5. **Build**: select **Install to game**, **Save as ZIP**, or **Save to folder**. The path of each texture is in the section **Where each texture goes**. The section is open, with a note above it, when a path was not read from an unpacked game folder: check the path before the build. The ZIP and the folder hold a `res_mods` folder. Copy it into the game's build folder (`bin\<build number>\`) and merge when asked.

A model is optional. [WoWS Toolkit](https://github.com/landaire/wows-toolkit) exports ships as GLB files with their textures. Each texture of the skin shows on the texture of the model with the same name (`ISB007_Lepanto_1945_a.dds` on `ISB007_Lepanto_1945`); **Show the texture being edited on** in **Files** changes the choice. A texture whose name fits no texture of the model goes on the one that shows the same picture, and the list of textures says so. This covers a model saved by a tool that drops the image names of the export; such a model lists each image under the name of the first material that shows it.

### Lepanto

The textures of the Italian battleship Lepanto are recognised by their file names. Their areas have names (hull paint, waterline band, wooden deck, and so on) and start with the fills of the Lepanto Skin Maker on the `main` branch: `hull_pattern`, `deck_pattern`, `super_pattern`, and `gun_pattern` images, a cover for the red and white marking stripes, and three outlined deck areas on the superstructure texture. `character.png` and `character2.png` take the preset stamp placements. **Match colors to the patterns** takes the single colours from the pattern images.

### Image on a part of a texture

**Look** has a section **Images on parts of the texture** for areas added by hand. It starts closed and opens with the first area. Use it to apply an image to a texture as a whole, or to a rectangle of it.

1. Select **Add whole texture**, or select **Draw a rectangle** and drag in the Texture view. Escape cancels the drawing.
2. Select **Choose image** in the entry of the area and pick a PNG, JPEG, BMP, TIFF, or DDS file. The image joins the pattern images. The list in the entry also offers the pattern images and **Single color**.
3. Set the options of the area:

| Option | Effect |
|---|---|
| **Image placement** | **Stretch over the area**: the image is drawn once and takes the width and height of the area. **Fit inside the area**: the image is drawn once at the largest size that keeps its proportions, in the middle of the area; the rest of the area keeps the texture. **Repeat**: the image repeats at the size set under **Pattern images**. Transparent parts of an image that is drawn once leave the texture as it is. |
| **Keep panel lines and shading of the texture** | Off: the fill replaces the texture in the area. On: the detail of the texture shows through the fill. |
| **Left**, **Top**, **Width**, **Height** | The rectangle in pixels of the texture file |
| **Draw again** | Draw the rectangle of the area again in the Texture view |

In the Texture view, click an area to select it, drag it to move it, and drag a corner to size it. A click beside the areas, or Escape, clears the selection. An area over the whole texture is changed in its entry only.

The areas are painted in their order: over the colour areas and the generated pattern, and under the stamps. A later area covers an earlier one. An area has hard edges and does not cut off stamps.

A build writes the texture with the header and the byte size of the original files, as for every other texture of the skin.

### Textures of the model

A ship export shows the hull with one color texture and each gun, radar, and fitting with a texture of its own. A build writes only the textures added to the skin: the other parts keep their game texture and stay gray in a skin that covers the hull alone.

With a GLB model loaded, **Files → Textures of the model** lists every color texture the model shows, the textures of the ship first. Each row gives the number of meshes and triangles that show the texture, and **Added** or **Missing**.

- Select a row to tint the meshes that show its texture amber in the 3D preview.
- **Add missing from folder** asks for a folder of unpacked game files and searches it and its subfolders for `<name>_a.dd0` to `<name>_a.dds` of each missing texture, with or without the `_skinned` of the model's image name. Each texture found is added with its group of files, and its areas are found as for any other texture. Camouflage masks are skipped. A copy inside `res_mods` is taken only when the folder holds no other copy. The search reads at most 1,000,000 files.
- The list under each added texture sets what its paint is filled with: **Keep the original**, **Generated pattern**, a pattern image, or **Single color**. The paint is the set of areas painted at the time; when none is, the main paint of the hull sides, superstructure, and equipment, or the likely hull paint of areas found by color. The other areas of the texture stay as they are, and the areas count as changed by hand afterwards.
- Tick several added textures, pick a fill under **Fill for the paint of the ticked textures**, and select **Apply to ticked**. **Tick all added** and **Clear ticks** set the ticks of the whole list.
- A gun, radar, or fitting texture (a name such as `BGM037_6in45_MK_XII` or `BRS038_Radar_Type_79`) carries a note: the game may use it on other ships too, and the skin changes it there as well. **Build → Where each texture goes** repeats the note.
- The images stored in the model file are shown in the preview only. They are never added to the skin or written as game files.

The path inside `res_mods` of each added texture is read from its unpacked folder. A texture outside a `content` folder gets a path guessed from its name, or none, and **Where each texture goes** opens with a note before the build.

### Models folder

The folder holds ship models as binary glTF (`.glb`) files, in any number. Subfolders are read four levels deep. The default folder is `Documents\World of Skins\Models`.

1. In **Files**, open the section **Models folder and options**. Select **Open folder** and copy the `.glb` files into it, or select **Choose folder** to use another folder.
2. Pick a model from the list under **Models folder**. The list is read again each time it opens.

When textures are added and no model is loaded, the model whose file name fits the texture name is loaded: `Lepanto.glb` fits `ISB007_Lepanto_1945_a.dds`. Letters and digits are compared, and the longest fitting name wins.

### Mesh list

With a GLB model loaded, the section **Meshes of the model** in the Files step lists every mesh of the file. The section starts closed. It opens when a mesh is clicked on the ship.

| Action | How |
|---|---|
| Hide or show a mesh | The checkbox of the mesh. The preview follows at once. |
| Select | Click the mesh in the list, or on the ship in the 3D preview while the Files step is open. The selected mesh is tinted blue, and the list scrolls to it. |
| Filter | Type part of a name, node path, material, or flag, such as `armour` or `no texture`. Several words must all fit. |
| **Show all**, **Hide all**, **Invert** | Act on the meshes that the list shows with the current filter |
| **Solo** | Shows the selected mesh alone |
| **Keep highest LOD** | Hides meshes that show an object at a lower level of detail than another mesh. Levels are read from names such as `Hull_LOD1`; 0 is the most detailed. |
| **Hide duplicates** | Hides meshes with the same triangles in the same place as an earlier mesh |
| **Hide untextured** | Hides meshes whose material has no base colour image |
| **Colour per mesh** | Draws each mesh in a colour of its own in place of its texture. The colour follows the position of the mesh in the file, so a mesh keeps its colour, and it is shown beside the mesh in the list. See-through meshes are drawn solid and cut-out meshes whole. |
| **Wireframe** | Draws the triangles of the model as lines, so the meshes behind show through. The lines are light, or in the colour of the mesh with **Colour per mesh** on. The model casts no shadow in this view. |
| **Save cleaned model** | Writes a copy of the model file without the hidden meshes, and `<name>.removed.txt` with one line per removed mesh. Materials, textures, and vertex data that only the removed meshes used are left out of the copy. The loaded file is not changed. |

Flags: `armour` (the armour model of a ship export, hidden after loading), `no texture`, `LOD n`, `duplicate`, and `overlaps` (another mesh has nearly the same bounding box).

The hidden meshes are remembered per model file, for the 200 files used last. A model that is back in its state after loading has no entry.

Hiding a mesh changes the preview and the cleaned copy only. A built skin is the same, and stamps are still cut off at the borders of hidden parts.

**Colour per mesh** and **Wireframe** show in the 3D preview while the Files step is open; the other steps show the skin. Both start off each time the app starts. They change the preview only: the skin, the saved skin, the built files, and the cleaned copy are the same. Hidden meshes stay hidden, and the selected mesh keeps its blue tint.

### Editing stamps

| Action | How |
|---|---|
| Select | Click the stamp in the Texture view, on the ship (with Shift or the 3D option), or in the list. Where stamps overlap, the selected one is taken, then the one drawn last. |
| Deselect | Click beside the stamps, press Escape, or select **Deselect** |
| Move, size, turn | Drag the stamp, a corner handle, or the round handle. The handles show in the Texture view. |
| Lock | The lock button of a stamp. The pointer passes over a locked stamp and its placement controls are turned off. |
| Hide | The eye button of a stamp. A hidden stamp is left out of the texture and of a build; its placement is kept. |
| Drawing order | The up and down buttons of a stamp. Later stamps are drawn over earlier ones. |
| Another texture | **Texture** in the stamp's entry, when the skin has several textures. The stamp keeps its relative position. |
| Undo, redo | **Undo** and **Redo**, or Ctrl+Z and Ctrl+Y, in the Placement step. One drag is one step. Moving a stamp to another texture clears the steps. |

The starboard strips of a hull texture can be mirrored in the texture. Turn on **Mirror** for a stamp there.

### Areas and ship parts

A texture of a ship has one colour of paint on many parts: the grey of the hull sides is also on the deck fittings and the roofs. With an imported model that shows the texture, the areas of a texture without a ship profile follow the parts of the ship. The triangles of the model are sorted by their place on the ship, and each piece of the texture takes the part of the triangles drawn there.

| Area | Part of the model | Fill at first |
|---|---|---|
| **Hull sides** | Hull plating at or above the waterline: the triangles joined edge to edge with the hull below the waterline, up to the deck | Pattern |
| **Superstructure** | Other faces of the hull: walls, masts, funnels | Pattern |
| **Guns and equipment** | Parts outside the `Hull` group of a WoWS Toolkit export | Pattern |
| **Decks** | Faces that point up, at or above the waterline: decks, platforms, roofs | Original |
| **Underwater hull** | Everything below the waterline | Original |

The pattern is the pattern image made for the part when one is loaded (a name that starts with Hull, Superstructure, Gun, or Deck), another loaded pattern image otherwise, and the generated pattern without one. A loaded Deck image goes on the decks.

On the hull sides, the superstructure, and the guns, the paint is picked by its colour, and its somewhat lighter and darker shades belong to it. Another colour of a part, such as a boot stripe or a marking, is an area of its own, named after the part and the colour, and keeps the original.

Export the whole ship from WoWS Toolkit, not one section of its hull (a model such as `…_MidBack`): the hull plating is followed from below the waterline along the whole hull.

Without a model that shows the texture, the areas are found by colour alone, and a colour on the hull sides and on the deck is one area.

### Gloss, metal, and depth

A color texture of the game (`<name>_a`) has a gloss and metal map (`<name>_mg`) and a normal map (`<name>_n`) beside it, each a group of `.dd0` to `.dds` files. Add the color texture from the folder the game files were unpacked to, with its `_mg` and `_n` files next to it. The maps are read from those files only, never from a model file.

In **Look**, each painted color area has three sliders once the maps are found:

| Slider | Range | Map | Effect |
|---|---|---|---|
| **Gloss** | −1 to 1 | `_mg`, red | Below 0 toward matte, above 0 toward full gloss. The variation of the original is kept: each pixel moves its share of the way. |
| **Metal** | −1 to 1 | `_mg`, green | Below 0 toward no metal, above 0 toward full metal, as for gloss. |
| **Depth of the pattern** | 0 to 1 | `_n`, red and green | The edges of the fill read as steps in the plating: the change of brightness the skin makes is turned into a slope and added to the normals of the original. |

A note above the areas says which maps are next to the texture. The 3D preview shows the changed maps on the meshes of the texture.

A build writes a map only when an area changes it: `_mg` when an area has a gloss or metal other than 0, `_n` when an area has a depth above 0. The files go to the path of the color texture inside `res_mods`, with `_mg` or `_n` in place of `_a`. Each file is a copy of its original:

- The header is copied byte for byte, and the format, size, and mip count stay as they are.
- Each level of the file is decoded, changed at its own size, and encoded again. Blocks of 4 by 4 pixels that the change leaves as they were keep the bytes of the original.
- Blue and alpha of `_mg`, and blue and alpha of `_n`, are not edited. In the blocks that are encoded again they shift by the error of the format: on average less than 2 levels of 255 in a test with one ship.
- A map in a format that cannot be written (any other than BC1, BC3, BC7, or uncompressed BGRA) stops the build with its file name. Nothing is converted.

The channels were read from the files of one cruiser: in `_mg` red is gloss (the inverse of the roughness of the WoWS Toolkit export) and green is metal; blue is a mask whose meaning is not known. In `_n` red and green hold X and Y of the normal and equal the normal map of the export; blue is not the Z of the normal and is kept.

### Stamps and ship parts

With an imported model, a stamp is cut off at the border of the part of the ship under its centre, so an emblem on the hull side does not spill onto the deck or the superstructure. The parts come from the model's texture layout: triangles that share a corner or use the same texels form one part.

Without a model, and with the built-in hulls, stamps are drawn whole. The colours of a texture do not show where a part ends: a striped deck is one part in several colours.

### 3D preview

The panel in the upper right corner of the 3D preview sets the camera and the scene. The settings are kept between sessions.

| Control | Effect |
|---|---|
| **Side**, **Top**, **Bow**, **Stern** | Move the camera to the starboard side, above the ship (bow to the right), ahead, or astern, at a distance that shows the whole ship |
| **Water** | Off (default): the ship in open space, in even light, with the hull visible down to the keel and from below. On: the ship at sea. |
| **Shadow and grid** | Draw the shadow of the ship and a grid of 10 and 50 metre cells on a floor below the keel. Without the sea only. |
| **Light direction** | Turn the light around the ship |

Above the preview, the turntable button rotates the ship and the reset button returns to the three-quarter view. Drag to orbit, scroll to zoom, right-drag to pan. The far clipping plane follows the size of the ship in open space.

### Preview without the skin

Turn off **Show skin** (the eye button above the preview) to see the ship without the skin. A **Skin hidden** label shows in the preview. Turn the switch on again to show the skin.

- The Texture view shows the source texture of the texture being edited, or a plain grey when it has none.
- With an imported GLB model, the 3D view shows the image stored in the model for every texture.
- With a built-in hull or an OBJ model, the 3D view shows the same texture as the Texture view.

The switch changes the preview only. **Install to game**, **Save as ZIP**, **Save to folder**, and the export of one image write the skin in either state. A new or opened skin is shown.

### Install location

**Install to game** writes to `<game>\bin\<newest build>\res_mods\<texture path>`. If `res_mods` contains folders named after game versions, the newest one is used.

The client streams a color texture from a group of files and loads the highest resolution available, so every file of the group is replaced:

| File | Content |
|---|---|
| `.dd0` | Full size (4096 for hull textures), one level |
| `.dd1` | Half size, one level |
| `.dd2` | Quarter size, one level |
| `.dds` | 512 pixels with a full mip chain |

When a source texture has its group files next to it, each built file copies the 128-byte header of its original and matches its size, format, and mip count. The client crashes on headers written by image converters.

When only some files of the group are next to the texture, for example the `.dd0` file alone, the whole group is still written. A file with an original copies its header; the others get a generated header with the same layout and values. A file that does not fit its extension, such as the `.dd0` file copied to `.dds`, counts as missing.

Without originals, all files are written with generated headers.

The texture path is taken from the folder of the source file when it sits under `content`. Otherwise it is guessed from the file name (`ISB` is an Italian battleship, `IGM` an Italian main gun). Check the guess against the game's folder layout. **Write streaming files** controls whether `.dd0`–`.dd2` are written for a texture without game files next to it. **Build** lists the files of the last build with their sizes, and the section **Build log** states which headers were copied.

Do not add textures from `res_mods`. Those files may already be modified; the app reports them. A coloured test grid, as installed in `res_mods` to map a texture, is not added.

Each game update creates a new build folder. Install skins again after an update. **Game → Installed skins** lists and removes installed files.

### Model files of the game

**Game → Ship models of the game** copies the model file (`.geometry`) of every ship out of the packages of the installed game. The game is not changed.

1. Select **Extract ship models** and choose a folder.
2. The app reads the index files in `<game>\bin\<newest build>\idx` and shows the number and the size of the files. Select **OK**.
3. The files are written under their paths in the game, for example `content\gameplay\usa\ship\battleship\<ship>\<ship>_Bow.geometry`. **Stop** ends the run after the file under way.

A ship file is a `.geometry` file in `content\gameplay\<nation>\ship`. **Also the models of guns, aircraft, and other equipment** takes every `.geometry` file in `content\gameplay`.

The folder gets a file `worldofskins-files.json` with the size and the checksum the index states for each file written. A later run into the same folder leaves a file alone while both are the same and the file is there, so after a game update only new and changed files are written.

The outcome of the run is listed below the buttons: files written, files unchanged, files that failed with the reason, files whose size differs from the index, and index files that could not be read.

The `.visual` files, which name the parts and materials of a model, are not extracted. According to WoWS Toolkit the game keeps their content in one database file (`content/assets.bin`), which the app does not read. The **Models** page needs a mod folder the game extracted, as described below.

### Ship models (experimental)

The **Models** page changes the 3D model of a ship: it hides parts and adds parts from model files. It works on a ship mod folder that the game writes, as described under *Ship modification* in [Wargaming's Mods API documentation](https://github.com/wgmods/Mods-API-Documentation/blob/main/docs/ShipModification/ShipModification.md). The app does not read models from the game's packages.

No file written by this page has been loaded in the game. Test in this order, so that a failure shows which step causes it:

1. Write the mod without changes and start the game. The ship must look as before.
2. Hide one part, write, and start the game.
3. Add one part file drawn with a ship material, write, and start the game. Then try a part drawn with its own image.

#### Get the mod folder

1. In `<game>\bin\<newest build>\res_mods`, create the folder `PnFMods` and an empty file `PnFModsLoader.py`.
2. Download the ModSDK from [wgmods/ModSDK](https://github.com/wgmods/ModSDK). Create the folder `PnFMods\ModsSDK.zip` and copy the folder of the ship from the SDK into it. The folder name is the ship ID, for example `ISB109_Lepanto`.
3. Create `PnFMods\ModsSDKExport\Main.py`:

   ```python
   API_VERSION = 'API_v1.0'

   contentSdk.extractSources('MyMod', 'ISB109_Lepanto')
   ```

4. Start the game. It stops at the login screen while it writes `PnFMods\MyMod`. Close it with the Task Manager.
5. Delete the folders `ModsSDKExport` and `ModsSDK.zip`. While `ModsSDKExport` exists, the game stops at the login screen.
6. On the **Models** page, select **Choose folder** and pick `PnFMods\MyMod`.

The page lists the ship IDs and models of the folder. The first write adds `Main.py` to the mod folder, with one `contentSdk.registerShipMod('<ship ID>')` line per ship folder, and `PnFModsLoader.py` beside `PnFMods` if it is missing. Files with these names that exist are left as they are.

#### Hide parts

Pick a model under **Parts of the ship**. The hull is split into the sections `_Bow`, `_MidFront`, `_MidBack`, and `_Stern`; guns, radars, and directors are models of their own. Each part is listed with its triangle count, levels of detail, and material. Tick **Hide** and select **Write to the mod folder**.

A hidden part is taken out of the `.visual` file of its model at every level of detail. Its mesh stays in the `.geometry` file. The armour and collision models do not change.

#### Add parts

A part file is a `.glb` or `.obj` file modelled in place on the ship: same position, scale, and axes as the ship export shown in Studio (Y up, bow towards -Z). Load the ship export into a 3D program, model the part where it belongs, and export the part alone.

1. Select **Add part files**.
2. **Goes on** names the model that takes the part. **Automatic** picks the hull section whose bounding box holds the middle of the part, or the nearest one. A part for a gun or radar model is modelled in the coordinates of that model and needs the model picked by hand.
3. **Drawn with** names the surface: a material of the ship, or the image or colour of the part file.
4. Select **Write to the mod folder**.

The meshes of the part are added to the `.geometry` file of the model as new vertex and index buffers, and to the `.visual` file as render sets named `WoS_<file>_<n>Shape`, at every level of detail. Triangles are mirrored into the game's left-handed coordinates. Normals are taken from the file or worked out from the triangles; tangents are worked out from the texture layout. A mesh with more than 65,534 vertices or triangles is cut into several.

A part drawn with its own surface gets a copy of the `.mfm` file of a ship material, named `wos_<file>_<n>.mfm`, with these textures beside it:

| File | Content |
|---|---|
| `_a.dds` | The base colour image of the part file, or its colour. BC1, or BC3 with transparency. |
| `_n.dds` | The normal map of the part file, or a level map |
| `_mg.dds` | Gloss and metal from the metal-roughness map of the part file, or the values the ship's map holds most often. The blue channel is the value the ship's map holds most often. |
| `_ao.dds` | White |

Images of a part file are reduced to 2048 pixels on the longer side and sized to powers of two.

#### Preview

**3D preview**, in the upper right corner of the page, shows the model above the lists. The model is built from the files the game wrote and the changes in the lists; nothing has to be written first. The choice is kept between sessions.

- The hull sections of a ship are shown together. A gun, radar, or other mounted model is shown alone when it is picked under **Parts of the ship**, because the mod folder does not hold its place on the ship.
- A part leaves the picture when **Hide** is ticked.
- A part file is drawn where a write puts it, with the surface picked under **Drawn with**. **Mark added parts** tints the meshes of the part files amber.
- A click on a row of the parts or of the part files tints its mesh blue. A click on a mesh in the preview selects its row and scrolls to it.
- Drag to orbit, scroll to zoom, right-drag to pan. **3/4**, **Side**, **Top**, **Bow**, and **Stern** move the camera to fixed positions. The camera stays where it is when a part is hidden or a part file changes. It returns to the three-quarter view when another ship or mounted model is shown, or when a part file changes the size of the model.

The preview draws the first level of detail of each part with the colour, normal, and metal-gloss maps named in its `.mfm` file. A map is read from its `.dds` file and reduced to 2048 pixels on the longer side. A mesh the game stores packed (`ENCD`: the vertex and index codecs of meshoptimizer, versions 0 and 1) is unpacked for the preview; its file is not changed. A note in the lower left corner names what is not drawn: a part whose packed mesh cannot be unpacked, with the reason, a model that cannot be read, or a part file that goes on a model the view does not show.

#### Restore

Before the first change to a file of the game, the file is copied to `_worldofskins\original` in the mod folder. Every write starts from these copies, so a write never builds on the one before. `_worldofskins\edits.json` holds the hidden parts and the part files of the last write, and the page shows them when the folder is opened again.

**Restore the game's files** puts the copies back and deletes the files the app created. `Main.py` and `PnFModsLoader.py` stay. The lists of the page keep their entries, so the changes can be written again.

A part file that cannot be read stops a write before any file changes.

### Explanations in the Studio

**Settings → Explanations in the Studio** shows or hides the line of text under each heading of the Studio that says what the section is for. Tooltips, warnings, and file details stay. The choice is applied at once and stored with the settings.

### App theme

**Settings → App theme** sets the look of the app. The choice is applied at once and stored with the settings.

- **World of Skins** (default): dark panels, brass for the primary actions and the selected step, cyan for the keyboard focus. Buttons, check boxes, sliders, lists, and menus are drawn by the app. The window has no title bar of Windows: a bar at the top of the window shows the icon, the name, and the version of the app and holds the minimize, maximize, and close buttons. Drag the bar to move the window and drag an edge to size it. On Windows 11 the window tells Windows where its maximize button is, so that the snap layouts menu opens when the pointer rests on the button; the button shows no tooltip there. The text is set in Roboto, and titles, buttons, and the step tabs in Roboto Condensed, the pair of fonts of the World of Warships website. The font files are part of the app.
- **Windows (system)**: the WPF Fluent theme in the mode Windows is set to, with the Windows accent color.
- **Windows light** and **Windows dark**: the WPF Fluent theme in that mode.

The Windows themes keep the title bar and the font of Windows.

The preview area of Studio is dark in every theme. A settings file written before the theme list existed starts with World of Skins.

## Data locations

| Data | Location |
| --- | --- |
| Skin library | `Documents\World of Skins` |
| Files unpacked from added ZIP archives | `Documents\World of Skins\Imports` |
| Ship models (`.glb`) | `Documents\World of Skins\Models`, or the folder chosen in Studio |
| Settings, install records, error log | `%AppData%\WorldOfSkins` |

## Bugs and feature requests

File both as [GitHub issues](https://github.com/natecastill0/Custom-WOWS-Skins/issues/new/choose).

- Bug reports: include the release tag of the download, the steps to reproduce, and the latest entries of `%AppData%\WorldOfSkins\error.log`.
- Feature requests: describe the problem first, then the proposed change.

Do not attach textures or models unpacked from the game. Name the ship and the texture file instead.

## Project layout

| Path | Contents |
| --- | --- |
| `src/WorldOfSkins.Core` | Pattern rendering, DDS and PNG codecs, game detection, mod installer, hull meshes, readers and writers for the game's `.geometry` and `.visual` files, reader for the game's index and package files (`.idx`, `.pkg`). No Windows dependencies. |
| `src/WorldOfSkins.App` | WPF app: views, view models, controls |
| `tests/WorldOfSkins.Core.Tests` | xUnit tests for the core library |
| `tools/RenderPreview` | Console tool that renders pattern sheets, hull previews, and the app icon, checks the mesh list and the cleaned copy of a model file (`meshes <file.glb> <folder>`), and writes the parts of a ship and the areas of its textures as pictures (`surfaces <file.glb\|demo> <folder>`) |

## Smoke test

`WorldOfSkins.exe --smoke-test <folder>` opens each page and walks through the Studio steps with generated files: two textures of a made-up ship in an unpacked folder, a model of two boxes with an armour box around the hull, a pattern image, and a stamp image. It adds an area over the whole texture and a rectangle with an image stretched over it, moves and sizes the rectangle, compares the painted texture with the image, and does the same with the image kept in its proportions. It checks that areas are named by their colour and that the sections of the Look and Build steps start closed or open as described above. It moves, undoes, and locks a stamp, checks that the stamp list shows the controls of the selected stamp only, hides and shows the explanations of the Studio with the setting, moves the preview camera to fixed positions with and without the sea, hides a mesh in the mesh list, and saves and reloads a cleaned model. It turns on **Colour per mesh**, **Wireframe**, and both, with and without a selected mesh, and counts in the picture of the preview the pixels in the colours of the two meshes, in the colour of the hidden armour box, in the tint of the selected mesh, and of the light lines. It turns both off and compares the picture with the one from before, and the skin with its saved form from before. It loads a copy of the model without image names and checks that both textures go on it by their pictures. It opens the App theme list, switches to Windows light, Windows dark, and back to the World of Skins theme, and checks that each took effect. It checks that the window has its own title bar in the World of Skins theme and the title bar of Windows in the Windows themes, and that the window names the place of its maximize button to Windows in the World of Skins theme only, before and after the switch of themes. It sends the window the pointer messages of Windows for that place, checks that the button shows the pointer over it and the press, maximizes the window with a press and a release, and checks that the content fills the work area of the screen. It checks that the World of Skins theme draws the weights Regular, Medium, and Bold of both fonts from the font files of the app, each from the file of that weight, and that Windows light has the font of Windows. It builds the skin to a folder and to a ZIP file, checks that the build progress bar starts empty, names a texture, and ends full, compares the files with the originals by name and size, reads the image fitted to a part of a texture back from the built file, hides and shows the skin on a built-in hull and on the model, and opens the skin again from its saved form. On the Models page it opens a generated ship mod folder with one hull section and waits for the 3D preview. It hides a part and checks that the mesh is hidden in the model on screen without a new build. It adds the generated model and an OBJ plate as part files, checks that their three meshes are in the preview, and counts the amber pixels in the picture of the preview with and without **Mark added parts**. It picks meshes the way a click on the preview does and checks that their rows are selected and that the picked mesh takes the blue tint. It writes the mod, reads the `.visual` and `.geometry` files back, checks the materials and textures of the added parts and the two scripts, opens the folder again, restores it, and compares the files with those from before. On the Game page it makes a game folder with two index files, one in each layout, and two packages, extracts the ship model files, compares them with the bytes packed, runs the extraction again to check that the files are left alone, and runs it with the equipment. It compares the picture of the Studio preview from before the Models page was opened with the picture after, because both previews draw with one graphics device. It saves pictures of the window content and of the whole screen to the folder, writes `result.txt`, and exits with code 0 on success. The GitHub Actions workflow runs it on a Windows runner.

## Releases

Pushing a tag named `v<version>` runs the workflow, then publishes the built executable and its SHA-256 checksum as a GitHub release. Tags that contain a hyphen, such as `v0.1.0-preview.1`, are published as pre-releases. The release text is read from `docs/releases/<tag>.md` when that file exists.

## Limitations

- BC7 is written in two of its eight modes: one set of endpoints with alpha (mode 6), or two subsets of opaque pixels (mode 3). A block of the original in another mode keeps its bytes unless the change reaches it.
- Gloss, metal, and depth were not checked in the game. The direction of the Y axis of the game's normal maps was not checked: the steps of the pattern may read as lowered where they should read as raised.
- The meaning of the blue channel of `_mg` and `_n` is not known. It is kept, within the error of the format in the blocks that change.
- The built-in hulls are generic shapes. They do not match the UV layout of game textures; import the ship's model for that.
- The preview does not use the game's engine. Lighting, water, and sky are separate implementations and differ from the client.
- Ship reflections, ambient occlusion, and bloom were checked on the Windows software rasterizer with the built-in hulls. They have not been run on a graphics adapter yet.
- The camera positions look along one axis with a perspective camera. There is no orthographic view, and the top view is tilted by one degree.
- GLB import was checked with one WoWS Toolkit export (a battleship: 355,069 triangles, 83 materials) through the loader and the development rasterizer in `tools/RenderPreview`. The Direct3D preview has been run with the built-in hulls and with a generated model of two boxes with two textures, not with a ship export. Normal maps are read with the glTF convention (+Y up).
- Without a model, colour areas are found by colour alone. Parts of a texture that share the colour of the hull paint are painted with it. The detection was checked with the hull and deckhouse textures of one ship.
- **Textures of the model** was checked with generated ships by the unit tests and the smoke test, and its list and folder search with the model and unpacked hull texture of one cruiser on a development machine (79 textures: the hull and 78 of guns and fittings). The game file names of gun and fitting textures were not checked: the search accepts `<name>_a` with and without `_skinned`. Paths inside `res_mods` guessed for gun textures were not checked in the game.
- The areas by the parts of the ship were checked with generated ships (the built-in hulls and a hull with a deckhouse on two textures) and, through `tools/RenderPreview surfaces`, with the model and hull texture of one cruiser from the game. They have not been run in the app with a ship from the game. The hull plating is the set of triangles joined edge to edge from below the waterline, so a wall that shares an edge with the plating counts as hull side, and a deck is a face that points up at or above the waterline. Guns and equipment are the parts outside the `Hull` group of a WoWS Toolkit export; a model without that group has none.
- A camouflage mask is recognised by its name (`<ship>_camo_<number>`). A mask under another name is taken as a skin texture.
- An area added by hand is a rectangle along the edges of the texture. It cannot be turned, and it does not follow the outline of a part of the ship.
- The areas added by hand have no undo. Moving and sizing them with the pointer is checked through the code behind the pointer, not with a mouse.
- A texture counts as a test grid when the difference between the strongest and the weakest colour channel of its pixels is above 80 on average, the limit of the Lepanto Skin Maker. A game texture above that limit is refused as well.
- Stamps are drawn in texture space. Parts of a model that use the same texels, such as mirrored port and starboard sides, all show a stamp placed on one of them.
- The parts of a model were checked with the hull and deckhouse textures of one ship export (340 and 776 parts). Without a model, stamps are not cut off at part borders.
- The models folder lists `.glb` files only, at most 2,000. A model is matched to a texture by file name alone.
- The colour grade applies to every texture of the skin as a whole, including areas that keep the original and the gun textures.
- The ship profile covers one ship. Areas of other ships come from the loaded model, or from colour alone without one, and have no deck outlines, marking covers, or preset placements.
- Drag and drop, pointer input in the Texture view, the keys of the Placement step, and dragging a stamp on the ship in 3D are not part of the smoke test. The smoke test calls the code behind them with file paths and texture positions.
- The title bar of the World of Skins theme was checked by the smoke test at one screen size and 100% display scaling. Not checked by hand: moving the window by the bar, a double-click on the bar, the window menu, sizing by the edges, a second screen, and other display scalings. The snap layouts menu of Windows 11 has not been seen on the maximize button of the bar: the build machine has no pointer, and the smoke test checks only the answers of the window to the messages Windows sends. Not checked by hand either: the button with a mouse, a pen, and touch. Dragging the window to a screen edge and the Windows key shortcuts are handled by Windows.
- The fonts of the World of Skins theme were looked at in the pictures of the smoke test, at 100% display scaling. Not checked by hand: other display scalings, and text in scripts the font files do not hold, which Windows draws in its own font.
- The stamp handles are hit-tested in the Texture view only. On the ship in 3D a stamp can be selected and moved, not sized or turned.
- A stamp dragged on the ship follows the texture position under the pointer. Where two parts of the model use the same texels, the stamp shows on both.
- Patterns are generated in texture space. On a ship model they break at the borders of the texture's UV islands.
- The scale of game model exports is estimated at 13.5 metres per unit.
- Embedded model textures are reduced to 2048 pixels on the longer side.
- Game models are not read from the game files.
- The armour model of a ship export is recognised by its materials: see-through, without a texture, and named `armor_…`. This was checked with one WoWS Toolkit export (12 armour meshes, 6,616 triangles). An armour model with other material names is drawn as an opaque shell over the ship until its meshes are hidden in the mesh list.
- The mesh list and the cleaned copy were checked with generated models, and with one WoWS Toolkit export through `tools/RenderPreview meshes` (498 meshes; the copy without the 12 armour meshes loads with the same geometry and materials as the kept meshes). That export has no levels of detail, duplicates, or untextured meshes besides the armour model, so those three actions have run on generated models only. The cleaned copy has not been opened in another glTF program.
- **Colour per mesh** and **Wireframe** were checked by the smoke test on a model of two boxes and an armour box, in the view without the sea. They have not been used by hand, and have not been shown with a ship export or at sea. The lines keep their width at any distance: a ship export with many small triangles fills with lines when seen from afar.
- The mesh list is for GLB files. An OBJ model is one mesh. A GLB file that uses an extension other than material extensions and the texture transform keeps the data of removed meshes in the cleaned copy.
- The file layout was checked against the colour, ambient occlusion, and metal-gloss textures of one ship and its guns. Generated headers equal the headers of that ship's eight colour texture files byte for byte; other ships were not compared. Normal maps use BC7 and cannot be read or written.
- Installed files have not been loaded in the game client yet.
- No ship model mod written by the Models page has been loaded in the game client. The `.geometry` reader and writer were checked against two files of a published ship mod (a hull section and a radar): both are written back byte for byte, every render set of their `.visual` files finds its mesh, and a part was added to each and read back. The mesh IDs are the MurmurHash3 of the render set name with `.vertices` or `.indices`; this holds for all 20 render sets of the two files. Files of the current game client, which the reference notes describe as compressed (`ENCD`), were not available: the app keeps such buffers as they are and adds uncompressed ones beside them, and whether the client loads that mix is not known.
- Added parts use the vertex layout `set3/xyznuvtbpc` (28 bytes). A model takes parts only when a mesh without bones at its first level of detail uses this layout. Parts are drawn at every level of detail of their model and are not drawn beyond its last one.
- An added part has no armour and no collision model. Whether a camouflage of the game colours a part drawn with a ship material, or with a copy of one, is not known.
- The blue channel of the game's normal and gloss maps holds a mask of unknown purpose. A normal map written for a part keeps the blue channel of the part file's map, or 255 for a level map.
- A material colour without an image gives a texture of one colour. The metallic and roughness factors of a material without a metal-roughness map are not used.
- The extraction of model files was not run on an installed game. The reader of the index and package files follows the reader of WoWS Toolkit and was checked with generated files in both layouts of the index, by the unit tests and by the smoke test. The checksum the index states for a file is not compared with the bytes written; a file whose size differs from the index is written and listed.
- The size of all ship model files of an installation is not known in advance. The app shows it before it writes, with a note when the drive has less space free.
- The 3D preview of the Models page was not run with a folder the current game extracted. It was checked with two files of a published ship mod (a hull section and a radar, without their materials and textures) through the development rasterizer in `tools/RenderPreview`, and with a generated mod in the Direct3D preview by the smoke test. The reading of the maps of a ship material was checked with generated files only.
- The unpacking of packed meshes (`ENCD`) was not run on a file of the game. The header of a packed buffer follows the `wowsunpack` crate of WoWS Toolkit, and the packed data follows the vertex and index codecs of meshoptimizer. The reader was checked with 1,383 buffers that the encoders of meshoptimizer 1.3 packed from generated data, in versions 0 and 1 of both codecs and with vertices of 4 to 256 bytes: each unpacks to what the decoders of meshoptimizer give. 81,720 damaged copies of them were refused or unpacked without any other error. These buffers are not in the repository; the unit tests hold four smaller ones that meshoptimizer packed, and pack their other buffers themselves. The index codec may start a triangle at another of its corners, which does not change the triangle. The packed data does not hold its vertex count: the count comes from the header.
- The 3D preview of the Models page does not draw a packed mesh (`ENCD`) that it cannot unpack: damaged data, or a version of the codecs after version 1. A note gives the number of such parts and the reason. A mounted model is shown alone, not at its place on the ship. A mesh with bones is drawn at rest. A texture is read from its `.dds` file, which holds the smaller sizes when the larger ones are in `.dd0` to `.dd2` files. A part file drawn with its own surface shows the maps of the file: the gloss values a write takes from the ship for a file without a metal-roughness map do not show. The camouflage, ambient occlusion maps, and light of the game are not reproduced.

## License

CC BY-NC-SA 4.0. See [LICENSE](LICENSE).

The font files in `src/WorldOfSkins.App/Assets/Fonts` are Roboto and Roboto Condensed 3.016, Copyright 2011 The Roboto Project Authors, under the SIL Open Font License 1.1. See [OFL.txt](src/WorldOfSkins.App/Assets/Fonts/OFL.txt). They are unchanged copies of the hinted static files of the [Roboto release](https://github.com/googlefonts/roboto-classic/releases/tag/v3.016).

The reader of the game's index and package files in `src/WorldOfSkins.Core/GamePackages.cs` follows the file layouts in the `wowsunpack` crate of [WoWS Toolkit](https://github.com/landaire/wows-toolkit), Copyright 2026 Lander Brandt, under the MIT License. See [wows-toolkit-MIT.txt](docs/licenses/wows-toolkit-MIT.txt). The header of a packed buffer of a `.geometry` file follows the same crate.

The reader of packed meshes in `src/WorldOfSkins.Core/MeshCodec.cs` follows the vertex and index codecs of [meshoptimizer](https://github.com/zeux/meshoptimizer), Copyright 2016-2026 Arseny Kapoulkine, under the MIT License. See [meshoptimizer-MIT.txt](docs/licenses/meshoptimizer-MIT.txt).

Not affiliated with or endorsed by Wargaming. World of Warships is a trademark of Wargaming.net.
