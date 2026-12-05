# PcPlay

A mod for PC Beat Saber 1.40.8 that lets you play straight from your pc with a mouse and keyboard. This is based off of @lastman2211 's "PadSaber" (https://github.com/lastman2211/PadSaber), just that you can now play with mouse and keyboard instead of a controller.

## What it does

- You swing your saber with the mouse. 
- Flat Mouse makes your saber actually follow your mouse instead of turning toward it. Down note? Swipe down. Sliced.
  - None shows your saber pointing into the screen right where your mouse is, so it looks the same everywhere and whatever's under your mouse gets cut.
  - Legacy shows your saber facing straight ahead from your mouse.
  - Trail hides the saber and gives you a fruit ninja style trail in your saber's color instead.
- Q for red, E for blue, or right click to swap. The new saber goes right where the old one was.
- Auto Switch picks the right saber color for the next note automatically.
- Autoplay plays the map for you, and it ducks and leans for walls aswell.
- Arrow keys (or A / S / D) lean and duck for walls
- Esc opens the pause menu instead of quitting the song.
- VSync toggle that actually stays on (the game and Camera2 like to turn it off).
- 2D menu: the whole menu sits flat on your screen and you just click stuff with the mouse.
  - Modifiers are a tab next to the song categories.
  - Scores drop down from a button above the title.
  - PlaylistManager's folder row sits under the song list.
- Shift+M turns the mouse sabers on or off mid song.

Score submission is turned off while PcPlay is controlling your sabers.

## What you need

- Beat Saber 1.40.8 with BSIPA (BSManager works great)
- SiraUtil 3.1 or newer
- BeatSaberMarkupLanguage (BSML) 1.12 or newer
- The game running in FPFC mode (the `fpfc` launch arg, BSManager has a toggle for it)

## How to install

1. Grab `PcPlay.dll` from the [latest release](../../releases/latest).
2. Drop it in your game's `Plugins` folder.
3. Launch the game in FPFC mode.

## Settings

- **Settings > Mod Settings > PcPlay:** Mouse Sabers, Hide Unused Saber, 2D Menu, VSync, Esc Opens Pause Menu.
- **Mods tab in the song setup panel:** Mouse Sensitivity, Auto Switch, Autoplay, Flat Mouse (None, Legacy or Trail).
- Everything else (keys, hand spots, reach, camera, dodge distance) is in `UserData/PcPlay.json`.

## Building it yourself

You need Windows and a modded Beat Saber 1.40.8 folder to build against.

```powershell
.\build.ps1 -Game "D:\BSManager\BSInstances\1.40.8"
```

It puts the dll in `bin\PcPlay.dll`. You can also set `BEATSABER_DIR` instead of using `-Game`.

## License

[CC0 1.0 Universal](LICENSE), so you can do whatever you want with it.
