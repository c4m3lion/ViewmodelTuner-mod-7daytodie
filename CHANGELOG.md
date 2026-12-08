# Changelog

## 1.4.0
- Zoom, like OptiFine's: hold Z to zoom the view in. Zoom Key (click, then press any key or mouse button), Zoom Mode (Hold or Toggle) and Zoom FOV in Options > Video > Viewmodel, or `vm zoom` in the console. Look speed slows down while zoomed; aiming keeps its own zoom

## 1.3.5
- Settings for single weapons: hold the weapon, then Options > Video > Viewmodel > Apply To > In Hand, or `vm weapon` in the console. Anything not set for a weapon follows the settings for all weapons
- New Options > Video > Weapons tab lists every weapon with its own settings and their values, with Reset per weapon and Reset All; `vm weapon clear all` does the same in the console
- Per-weapon settings are saved in `weapons.txt` next to `settings.txt`, listing only what differs
- New Change Weapon FOV switch: Off only moves the weapon and leaves the FOV alone (`vm fov off`)
- Works next to other FOV mods such as Custom FPV FOV: when another mod changes the weapon FOV, Viewmodel Tuner leaves the FOV to it and only moves the weapon
- Muzzle flash and other screen-space weapon effects keep their size at a changed weapon FOV
- Optional Fix Floating Arrow switch (off by default, `vm arrowfix on`): puts a bow's loaded arrow back on the bow when the game leaves it on the hand, for example after starting with a bow equipped. Game 3.5 fixes this itself
- `vm debug` writes weapon, arrow and camera details to the log, for bug reports

## 1.2.0
- First public version, renamed from ViewmodelTweak to Viewmodel Tuner
- Settings moved to the user data folder, so updates and mod managers do not reset them
- Does nothing on dedicated servers
- If a game update breaks one patch, the others keep working
- Unique option names, to avoid clashes with other mods

## 1.1.0 (private)
- Viewmodel tab in Options > Video with live preview

## 1.0.0 (private)
- Weapon FOV and position with the `vm` console command
