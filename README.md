![Custom Paintings icon](https://raw.githubusercontent.com/Skeptic043/sailwind-custom-paintings/main/icon.png)

# Custom Paintings

Change purchased paintings to display custom images of your choice

## Install

### Mod managers

Install Custom Paintings through [Sailwind Mod Synchronizer](https://github.com/foxyv/SailwindModSynchronizer/releases/latest), r2modman or Thunderstore Mod Manager, then launch Sailwind through your manager. Dependencies are installed automatically.

### Manual installation

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) in your Sailwind game folder, following its installation instructions.
2. Download and extract the [Custom Paintings ZIP](https://github.com/Skeptic043/sailwind-custom-paintings/releases/latest). Copy its `BepInEx/plugins/CustomPaintings` folder into `BepInEx/plugins` in your Sailwind folder.
3. Launch Sailwind normally.

## How it works

![Two custom paintings in a ship's cabin, one with the Oil filter](https://raw.githubusercontent.com/Skeptic043/sailwind-custom-paintings/main/assets/paintings.jpg)

Add your `Picture folders` in the settings, then look at or hold a painting you own and press R to open the picture menu. From there you can pick a PNG or JPG from your folders, or use `Random Picture` to have the painting change between pictures from a folder on its own. The menu also lets you fit, rotate or filter the picture, and `Original Art` resets the painting to it's default look. Nailed paintings can be changed too, even though they don't show the prompt.

## Configuration

Settings can be found in `BepInEx/config/com.skeptic043.sailwind.custompaintings.cfg` after the first launch, or in game with [BepInEx Configuration Manager](https://github.com/BepInEx/BepInEx.ConfigurationManager). Changes made apply immediately.

| Setting | Default | Options |
| --- | --- | --- |
| `Picture folders` | Blank | Folders to choose pictures from, separated by `\|`, for example `D:\Pictures \| E:\Ship Art`. |
| `Maximum size` | `1024` | Pictures larger than this size are shrunk to match. `1024`, `2048` or `4096`. |
| `Compress pictures` | `true` | Store pictures compressed in video memory, using about a sixth of the memory with a slight loss of quality. |
| `Screenshot key` | `F2` | The key that saves a screenshot. |
| `Screenshot folder` | Blank | Where screenshots are saved. Blank uses `BepInEx/Custom Paintings Screenshots`. |
| `Screenshot notification` | `true` | Shows a "Screenshot taken" notification after each screenshot. |
| `Random interval` | `10` | Minutes between picture change with random paintings enabled. |
| `Random changes` | `All paintings` | Intervals apply to all paintings or are set per painting (`Per painting`). |
| `Shared exclusions` | `false` | Exclusions apply globally when enabled. Exclusions apply per painting when disabled. |
| `Oil strength` | `50` | How strongly the `Oil` filter turns pictures into brush strokes, from `0` to `100`. |
| `Pixelation` | `50` | How large the `Pixel` filter's pixels are, from `0` (256 across) to `100` (32 across). |

## Compatibility

No known incompatibilities.

## AI Use

AI was used to write all of the code in this project. The original design direction, testing, debugging, and release decisions are my own. If you prefer not to use mods developed with AI assistance, I understand and respect that choice.

## Links

[Report an issue](https://github.com/Skeptic043/sailwind-custom-paintings/issues) · [Source code](https://github.com/Skeptic043/sailwind-custom-paintings) · [Release notes](https://github.com/Skeptic043/sailwind-custom-paintings/blob/main/CHANGELOG.md) · [Build instructions](https://github.com/Skeptic043/sailwind-custom-paintings/blob/main/BUILDING.md) · [License](https://github.com/Skeptic043/sailwind-custom-paintings/blob/main/LICENSE) · [Support on Ko-fi](https://ko-fi.com/skeptic043) · skeptic043
