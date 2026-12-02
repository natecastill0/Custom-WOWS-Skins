# World of Skins

Windows desktop app that generates camouflage skins for World of Warships, previews them on a 3D hull, and installs them as client-side mods.

![Cruiser preview with a dazzle pattern](docs/preview-cruiser.png)

The images in `docs/` are produced by `tools/RenderPreview`, not captured from the app window.

## Features

- Eight pattern generators: dazzle, splinter, disruptive, bands, tiger, digital, hex, solid
- Thirteen built-in palettes and a color picker for each of the four colors
- Scale, rotation, detail, distortion, edge softness, and seed controls
- Weathering layers: hull plating, grime, rust, fade
- 3D preview at sea with orbit, zoom, pan, and turntable, rendered with Direct3D 11: physically based shading, sun shadows, animated ocean, procedural sky, filmic tone mapping
- Four built-in hulls (destroyer, cruiser, battleship, carrier)
- Import of a ship texture (DDS, PNG, JPEG, BMP, TIFF) to recolor it with tint, multiply, or overlay blending
- Import of a ship model (binary glTF `.glb` or Wavefront OBJ) to preview the skin on the ship's own geometry and UV layout. GLB files keep their base colour, normal, and metallic-roughness textures.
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
3. Optional: select **Import model** to load the ship's model for the 3D preview. [WoWS Toolkit](https://github.com/landaire/wows-toolkit) exports ships as GLB files with their textures. In **Apply skin to**, choose the material that shows the skin; the material that uses the imported texture is selected when the names match.
4. Select **Install to game**. The texture path is filled in when the imported file sits under a `content` folder.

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

Without originals, the files are written with the same layout and header values. **Write streaming files** controls whether `.dd0`–`.dd2` are written.

Do not import textures from `res_mods`. Those files may already be modified.

Each game update creates a new build folder. Install skins again after an update. **Game → Installed skins** lists and removes installed files.

## Data locations

| Data | Location |
| --- | --- |
| Skin library | `Documents\World of Skins` |
| Settings, install records, error log | `%AppData%\WorldOfSkins` |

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
- GLB import is covered by unit tests with generated files. It has not been run against a WoWS Toolkit export yet. Normal maps are read with the glTF convention (+Y up).
- Embedded model textures are reduced to 2048 pixels on the longer side.
- Game models are not read from the game files.
- The file layout was taken from the hull textures of one ship. Other texture types can differ; import the originals so their headers are copied.
- Installed files have not been loaded in the game client yet.

## License

CC BY-NC-SA 4.0. See [LICENSE](LICENSE).

Not affiliated with or endorsed by Wargaming. World of Warships is a trademark of Wargaming.net.
