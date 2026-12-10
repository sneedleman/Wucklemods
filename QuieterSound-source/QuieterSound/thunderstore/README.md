# QuieterSound

Turns down one specific sound effect in White Knuckle. Every other sound, and everything else in the game, is left alone.

## Settings

Change these in your mod manager's config editor (file: `BepInEx/config/jimspilker.whiteknuckle.quietersound.cfg`):

| Setting | Default | What it does |
|---|---|---|
| `SoundName` | *(the target sound)* | The sound to turn down. Several can be separated by commas. |
| `Volume` | `0.3` | How loud that sound is compared to normal. `0` = silent, `1` = unchanged. |
| `LogSoundNames` | `false` | Prints each sound's name to the BepInEx console as it plays, so you can target a different one. |

## Install

Install with r2modman, Thunderstore Mod Manager or Gale. BepInEx is installed automatically.
