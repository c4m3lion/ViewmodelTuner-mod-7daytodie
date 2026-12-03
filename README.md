# Viewmodel Tuner

Adjustable first-person weapon FOV and position for 7 Days to Die V3.4 (b10).

- `ViewmodelTuner/`: the mod folder that goes into the game's `Mods` folder
- `src/ViewmodelTuner.cs`: source code
- `build.sh`: builds the DLL and the release zip
- `NEXUS_PAGE.txt`: text for the Nexus page
- `CHANGELOG.md`: version history
- `archive/`: the earlier private versions, named ViewmodelTweak

## Build

```bash
GAME_DIR="/path/to/7 Days To Die" CSC="csc" ./build.sh
```

`CSC` can be any C# compiler command, for example `dotnet /path/to/csc.dll`. Change the version in `ViewmodelTuner/ModInfo.xml`.

## How it works

Harmony patches on `vp_FPWeapon.Update` (weapon FOV), `vp_FPWeapon.DefaultPosition` (position when not aiming), `ItemValue.GetPropertyOverride` (weapon FOV while aiming), `CameraMatrixOverride.UpdateRendererList` (size of screen-space weapon particles) and `XUiC_OptionsVideo.Init` (the Viewmodel options tab). The Weapons options tab has its own controller, `XUiC_VmWeapons`, with its row layout in `Config/XUi_Menu/templates.xml`.

Settings live in the user data folder under `ViewmodelTuner/`: `settings.txt` for all weapons and `weapons.txt` for single weapons by item name, listing only the values that differ. The weapon in hand uses its own values and the global ones for the rest.

If another mod patches `vp_FPWeapon.UpdateZoom` or `SnapZoom` (for example Custom FPV FOV), Viewmodel Tuner leaves the weapon FOV alone and only moves the weapon. The log names the other mod's Harmony id.
