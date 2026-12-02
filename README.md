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

Harmony patches on `vp_FPWeapon.Update` (weapon FOV), `vp_FPWeapon.DefaultPosition` (position when not aiming), `ItemValue.GetPropertyOverride` (weapon FOV while aiming) and `XUiC_OptionsVideo.Init` (the options tab).
