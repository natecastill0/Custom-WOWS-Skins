# World of Skins

Windows desktop app that generates camouflage skins for World of Warships, previews them on a 3D hull, and installs them as client-side mods.

![Studio page with the 3D preview](docs/studio.png)

The screenshot is captured by the smoke test on a build machine without a graphics adapter.

## Features

- Eight pattern generators: dazzle, splinter, disruptive, bands, tiger, digital, hex, solid
- Thirteen built-in palettes and a color picker for each of the four colors
- Scale, rotation, detail, distortion, edge softness, and seed controls
- Weathering layers: hull plating, grime, rust, fade
- Stamps: images such as an emblem or a character, placed on the skin with position, size, rotation, and mirror controls. A white background is cut away. With a ship model loaded, a stamp is cut off at the border of the part of the ship under its centre.
- Colour grade of the finished texture: saturation, gamma, contrast
- 3D preview at sea with orbit, zoom, pan, and turntable, rendered with Direct3D 11: physically based shading, sun shadows, animated ocean with ship reflections, procedural sky, ambient occlusion, bloom, filmic tone mapping
- Four built-in hulls (destroyer, cruiser, battleship, carrier)
- Import of a ship texture (DDS, PNG, JPEG, BMP, TIFF) to recolor it with tint, multiply, or overlay blending
- Repaint by colour area: the pattern covers the hull paint of an imported texture and leaves decks, the waterline band, and markings as they are. Panel lines and weathering of the texture show through the paint.
- Import of a ship model (binary glTF `.glb` or Wavefront OBJ) to preview the skin on the ship's own geometry and UV layout. GLB files keep their base colour, normal, and metallic-roughness textures.
- Models folder: every `.glb` file in the folder is listed in Studio. The model whose file name fits an imported texture is loaded with it.
- Export to DDS (BC1, BC3, uncompressed BGRA, with mipmaps) or PNG
- Detection of the Steam install, the current build folder, and its `res_mods` folder
- Install and removal of skins, with a backup of any file that is replaced
- Skin library stored as `.wosskin` JSON files
- Light, dark, and system themes using the WPF Fluent theme and the Windows accent color

## Download

Download `WorldOfSkins.exe` from the [releases page](https://github.com/natecastill0/Custom-WOWS-Skins/releases). The executable is self-contained and not signed; Windows SmartScreen shows a warning on first start.

## Requirements

- Windows 10 version 1809 or later. The Mica backdrop requires Windows 11.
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

### Generate a pattern

1. Open **Studio** and pick a pattern and a palette.
2. Adjust the shape and weathering sliders. **Randomize** picks a pattern, palette, and seed.
3. Select **Export** to write a DDS or PNG file.

### Recolor a ship texture

1. Extract the ship's albedo texture (`_a`) from the game files with an unpacker. Keep the `.dd0`, `.dd1`, `.dd2`, and `.dds` files together in one folder.
2. In **Source files**, select **Import texture** and choose any file of the group. The largest one is loaded.
3. The colours found in the texture appear under **Paint only the selected colors**, with the hull paint selected. Select or clear colours to change where the pattern goes. Clear the check box to cover the whole texture.
4. Optional: load the ship's model for the 3D preview. [WoWS Toolkit](https://github.com/landaire/wows-toolkit) exports ships as GLB files with their textures. Pick the model under **Models folder**, or select **Import model** for a file elsewhere. In **Apply skin to**, choose the texture that shows the skin; the one that matches the imported texture file is selected (`ISB007_Lepanto_1945_a.dds` matches `ISB007_Lepanto_1945`).
5. Optional: in **Stamps**, select **Add stamp** and choose an image. Move it with the sliders, or switch the preview to **Texture** and click or drag where it belongs. With a model loaded, clear **Keep on one part of the ship** to let a stamp run over neighbouring parts.
6. Optional: in **Color grade**, adjust saturation, gamma, and contrast.
7. Select **Install to game**. The texture path is filled in when the imported file sits under a `content` folder.

### Models folder

The folder holds ship models as binary glTF (`.glb`) files, in any number. Subfolders are read four levels deep. The default folder is `Documents\World of Skins\Models`.

1. In **Source files**, select **Open folder** and copy the `.glb` files into it, or select **Choose folder** to use another folder.
2. Pick a model from the list under **Models folder**. The list is read again each time it opens.

When a texture is imported and no model is loaded, the model whose file name fits the texture name is loaded: `Lepanto.glb` fits `ISB007_Lepanto_1945_a.dds`. Letters and digits are compared, and the longest fitting name wins.

### Stamps and ship parts

With an imported model, a stamp is cut off at the border of the part of the ship under its centre, so an emblem on the hull side does not spill onto the deck or the superstructure. The parts come from the model's texture layout: triangles that share a corner or use the same texels form one part.

Without a model, and with the built-in hulls, stamps are drawn whole. The colours of a texture do not show where a part ends: a striped deck is one part in several colours.

### Install location

Skins are written to `<game>\bin\<newest build>\res_mods\<texture path>`. If `res_mods` contains folders named after game versions, the newest one is used.

The client streams a color texture from a group of files and loads the highest resolution available, so every file of the group is replaced:

| File | Content |
|---|---|
| `.dd0` | Full size (4096 for hull textures), one level |
| `.dd1` | Half size, one level |
| `.dd2` | Quarter size, one level |
| `.dds` | 512 pixels with a full mip chain |

When the imported texture has its group files next to it, each installed file copies the 128-byte header of its original and matches its size, format, and mip count. The client crashes on headers written by image converters.

When only some files of the group are next to the texture, for example the `.dd0` file alone, the whole group is still written. A file with an original copies its header; the others get a generated header with the same layout and values. A file that does not fit its extension, such as the `.dd0` file copied to `.dds`, counts as missing.

Without originals, all files are written with generated headers.

The texture path is taken from the folder of the imported file when it sits under `content`. Otherwise it is guessed from the file name (`ISB` is an Italian battleship, `IGM` an Italian main gun). Check the guess against the game's folder layout. **Write streaming files** controls whether `.dd0`–`.dd2` are written.

Do not import textures from `res_mods`. Those files may already be modified.

Each game update creates a new build folder. Install skins again after an update. **Game → Installed skins** lists and removes installed files.

## Data locations

| Data | Location |
| --- | --- |
| Skin library | `Documents\World of Skins` |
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
| `src/WorldOfSkins.Core` | Pattern rendering, DDS and PNG codecs, game detection, mod installer, hull meshes. No Windows dependencies. |
| `src/WorldOfSkins.App` | WPF app: views, view models, controls |
| `tests/WorldOfSkins.Core.Tests` | xUnit tests for the core library |
| `tools/RenderPreview` | Console tool that renders pattern sheets, hull previews, and the app icon |

## Smoke test

`WorldOfSkins.exe --smoke-test <folder>` opens each page, saves a screenshot of each to the folder, writes `result.txt`, and exits with code 0 on success. The GitHub Actions workflow runs it on a Windows runner.

## Releases

Pushing a tag named `v<version>` runs the workflow, then publishes the built executable and its SHA-256 checksum as a GitHub release. Tags that contain a hyphen, such as `v0.1.0-preview.1`, are published as pre-releases. The release text is read from `docs/releases/<tag>.md` when that file exists.

## Limitations

- BC7 textures cannot be imported. Convert them to PNG or DXT5 first.
- The built-in hulls are generic shapes. They do not match the UV layout of game textures; import the ship's model for that.
- The preview does not use the game's engine. Lighting, water, and sky are separate implementations and differ from the client.
- Ship reflections, ambient occlusion, and bloom were checked on the Windows software rasterizer with the built-in hulls. They have not been run on a graphics adapter yet.
- GLB import was checked with one WoWS Toolkit export (a battleship: 355,069 triangles, 83 materials) through the loader and the development rasterizer in `tools/RenderPreview`. The Direct3D preview has been run with the built-in hulls and with a generated model of two boxes, not with a ship export. Normal maps are read with the glTF convention (+Y up).
- Colour areas are found by colour alone. Parts of a texture that share the colour of the hull paint are painted with it. The detection was checked with the hull and deckhouse textures of one ship.
- Stamps are drawn in texture space. Parts of a model that use the same texels, such as mirrored port and starboard sides, all show a stamp placed on one of them.
- The parts of a model were checked with the hull and deckhouse textures of one ship export (340 and 776 parts). Without a model, stamps are not cut off at part borders.
- The models folder lists `.glb` files only, at most 2,000. A model is matched to a texture by file name alone.
- The colour grade applies to the whole texture, including areas of a source texture that the pattern leaves alone.
- Patterns are generated in texture space. On a ship model they break at the borders of the texture's UV islands.
- The scale of game model exports is estimated at 13.5 metres per unit.
- Embedded model textures are reduced to 2048 pixels on the longer side.
- Game models are not read from the game files.
- The file layout was checked against the colour, ambient occlusion, and metal-gloss textures of one ship and its guns. Generated headers equal the headers of that ship's eight colour texture files byte for byte; other ships were not compared. Normal maps use BC7 and cannot be read or written.
- Installed files have not been loaded in the game client yet.

## License

CC BY-NC-SA 4.0. See [LICENSE](LICENSE).

Not affiliated with or endorsed by Wargaming. World of Warships is a trademark of Wargaming.net.
