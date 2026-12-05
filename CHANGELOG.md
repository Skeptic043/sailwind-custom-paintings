# Changelog

## 0.2.4

### New
- `Random Picture` shows a random picture from the selected folder, changed when the game loads or on a timer
  - The random picture and timer settings can be set per painting
- `Exclude` leaves selected folders/pictures out of random selection
- Pictures remember their rotation
- Added the `Filter` option, which offers an `Oil` or `Pixel` look. Intensity can be adjusted in the config
- Reopening the picture menu within 5 minutes returns to the same folder and page

### Changed
- The `Back` button has been moved to the bottom of the menu

### Fixed
- Closing the picture menu no longer picks up the painting if it isn't nailed down

## 0.1.10

### Added
- Pictures can be rotated with the new Rotation button
- Press F2 to take a screenshot that is saved to a folder of your choosing for use with your paintings

### Fixed
- Picture menu buttons no longer drift away from the cursor while the boat moves

## 0.1.7

### Changed
- New users have their default picture quality set to 1024 pixels. This uses 25% of the memory that 2048-pixel pictures use, and the 2048-pixel option remains in the config
- Preparing a picture is spread over several frames to avoid a hitch
- Browsing in the picture menu for a long period of time no longer saves every thumbnail to memory
- Looking around no longer creates small amounts of garbage every frame

## 0.1.6
### Initial Release
- Allows interacting with paintings to replace the normal picture with a custom photo
