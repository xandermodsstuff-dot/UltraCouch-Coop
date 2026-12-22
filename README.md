<div align="center">

<img src="docs/images/logo.png" alt="ULTRACOUCH CO-OP" width="560">

### Two-player local split-screen for ULTRAKILL

A FULL SPLITSCREEN MOD FOR ULTRAKILL

[![ULTRAKILL](https://img.shields.io/badge/ULTRAKILL-Steam-b00000?style=for-the-badge&labelColor=1a1a1a)](https://store.steampowered.com/app/1229490/ULTRAKILL/) [![BepInEx](https://img.shields.io/badge/BepInEx-5.4-e8e8e8?style=for-the-badge&labelColor=1a1a1a)](https://github.com/BepInEx/BepInEx) [![Players](https://img.shields.io/badge/players-2_local-f0b400?style=for-the-badge&labelColor=1a1a1a)](#how-to-play) [![Status](https://img.shields.io/badge/status-beta-3a7bd5?style=for-the-badge&labelColor=1a1a1a)](#known-limitations) [![Release](https://img.shields.io/github/v/release/xandermodsstuff-dot/UltraCouch-Coop?style=for-the-badge&labelColor=1a1a1a&color=6a3fb5&label=release)](https://github.com/xandermodsstuff-dot/UltraCouch-Coop/releases/latest)

**[⬇ Download](https://github.com/xandermodsstuff-dot/UltraCouch-Coop/releases/latest)** · **[Features](#features)** · **[Install](#installation)** · **[How to play](#how-to-play)** · **[Settings](#settings)** · **[FAQ](#faq)**

<br>

<img src="docs/images/cyber-grind.jpg" alt="Two players fighting a Cyber Grind wave side by side" width="100%">

<sub>The Cyber Grind, side by side. Each player has their own view, weapons, HUD and style meter.</sub>

</div>

<br>

## What is this?

**ULTRACOUCH CO-OP** turns ULTRAKILL into a couch co-op game. Plug in a controller, or a second keyboard and
mouse, start a level, and the screen splits in two: each player gets their own V1 with their own camera, guns, arms, health, stamina, style meter and HUD,
in the same world, fighting the same enemies.

It covers the whole campaign, from the Prelude through Fraud, plus the Cyber Grind and the Sandbox. It runs entirely
in memory on top of the game. Nothing in your game folder is changed, and with the mod switched off the game is
exactly as it was.

<br>

## Features

<table>
<tr>
<td width="50%" valign="top">

### 🎮 True split-screen
- **Side by side** or **top and bottom**, switchable at any time.
- One player on keyboard and mouse and one on a controller, or **a keyboard and mouse each**.
- Each player's devices move only their own V1, never the other's.

</td>
<td width="50%" valign="top">

### 🤖 Two complete V1s
- Each player has their own weapons, arms, variations and weapon wheel.
- Separate health, stamina, hard damage, style meter and HUD.
- You see your partner's V1 in the world, holding the gun they hold.

</td>
</tr>
<tr>
<td valign="top">

### 🩸 Blood revive
- A downed player isn't out. Their partner has **15 seconds** to collect **200 blood** from enemies to bring them back.
- Miss it and they return at the next checkpoint.
- Both down? Restart from the last checkpoint, together.

</td>
<td valign="top">

### 👹 Enemies fight both of you
- Every enemy picks a target: the nearest player it can see, or whoever just hurt it.
- Projectiles, beams, explosions and hazards hit the player they actually touch.
- Optional **double enemy and boss health** for a fairer fight.

</td>
</tr>
<tr>
<td valign="top">

### 🚪 Levels made for two
- Combat rooms wait until both players are inside before they lock.
- Checkpoints, doors, secrets, teleports, cutscenes and level endings all work for two.
- Stuck behind? Hold one button to regroup with your partner.

</td>
<td valign="top">

### 🎨 Yours, separately
- Pick your own **V1 colours** at any shop terminal (presets or paint, metal and light sliders).
- Your own FOV, sensitivity, controls and assists, saved per player.
- Optional **PvP**, with coins that can ricochet into your friend.

</td>
</tr>
</table>

<br>

## Screenshots

<table>
<tr>
<td width="50%"><img src="docs/images/sandbox.jpg" alt="Sandbox: player 1 watches player 2's gold V1 take on a crowd"></td>
<td width="50%"><img src="docs/images/limbo-top-and-bottom.jpg" alt="Limbo in top-and-bottom layout"></td>
</tr>
<tr>
<td align="center"><sub><b>Sandbox.</b> Player 1 sees player 2's gold V1 in the fight; player 2's half flashes from the hit they just took.</sub></td>
<td align="center"><sub><b>1-1, top and bottom.</b> Same level, two players, looking two different ways.</sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/images/revive.jpg" alt="Revive meter shown on both halves while player 2 is down"></td>
<td width="50%"><img src="docs/images/options.jpg" alt="The SPLITSCREEN settings tab"></td>
</tr>
<tr>
<td align="center"><sub><b>Blood revive.</b> The meter and the time left show on both halves.</sub></td>
<td align="center"><sub><b>The SPLITSCREEN tab,</b> right inside the game's own settings menu.</sub></td>
</tr>
</table>

<br>

## Requirements

| | |
|---|---|
| **Game** | ULTRAKILL on Steam (Windows), current version |
| **Mod loader** | [BepInEx 5](https://thunderstore.io/c/ultrakill/p/BepInEx/BepInExPack/) (BepInExPack 5.4.2305), easiest through [r2modman](https://thunderstore.io/package/ebkr/r2modman/) |
| **Hardware** | A keyboard and mouse, plus either a controller that ULTRAKILL recognises (for example an Xbox or PlayStation controller) or a second keyboard and mouse |
| **Players** | Two, on the same PC. There is no online play. |

<br>

## Installation

**[⬇ Download the latest release](https://github.com/xandermodsstuff-dot/UltraCouch-Coop/releases/latest)**: under
**Assets**, get `UltraCouch_Coop-<version>.zip`.

**With r2modman (recommended)**

1. Install [r2modman](https://thunderstore.io/package/ebkr/r2modman/), choose **ULTRAKILL** and create a new profile
   (or use one you already have).
2. In the profile, search the online mods for **BepInExPack** and install it.
3. Click **Settings**, then **Import local mod**, and choose the `UltraCouch_Coop-<version>.zip` you downloaded. Don't
   unzip it first. If r2modman asks for any details, keep what it fills in and confirm.
4. Click **Start modded**. Once the game is at the main menu, the mod is ready.

<details>
<summary><b>Or put the DLL in by hand</b></summary>
<br>

1. Do steps 1 and 2 above.
2. In r2modman, click **Settings**, then **Browse profile folder**. Open `BepInEx`, then `plugins`, and make a folder
   called `UltrakillSplitscreen`.
3. Put `UltrakillSplitscreen.dll` (also on the release page, under **Assets**) into that folder.
4. Click **Start modded**.

</details>

**Checking it loaded:** open the game's **Options**. You should see a **SPLITSCREEN** tab under **GENERAL**.

**Updating:** remove the old version in r2modman first, then import the new zip the same way. Your split-screen
settings are kept.

<br>

## How to play

1. Connect a controller **before** you load a level (or see [Two keyboards and mice](#two-keyboards-and-mice)).
2. Start any campaign level, the Cyber Grind or the Sandbox.
3. The screen splits. Player 1 is on the **left** (or **top**), player 2 on the **right** (or **bottom**).

Menus and the level select stay single-screen. Split-screen starts when a level loads. If no controller is connected,
the level plays as normal single-player.

| | Player 1 (default) | Player 2 (default) |
|---|---|---|
| **Device** | Keyboard and mouse | Controller |
| **Controls** | Your normal keybinds | The game's controller layout, rebindable per player |
| **Pause** | Esc pauses both players | Start pauses both players |
| **Regroup** | Hold **Tab** for 2 seconds | Hold **View / Select** for 2 seconds |

- **Pausing:** either player can pause, which pauses both. The pause menu belongs to whoever opened it: only their
  device moves through it, and the settings pages change only *their* settings (the header reads
  **PAUSED: PLAYER 2** when player 2 opened it).
- **Regroup:** if one player falls behind (a one-way drop, a pit, a missed jump), hold the level stats button for two
  seconds to appear next to your partner.
- **Swapping devices:** set **KEYBOARD AND MOUSE** to **PLAYER 2** on the SPLITSCREEN tab, and player 1 gets the
  controller. Controls follow the device: keybinds and mouse sensitivity stay with the keyboard, the controller
  layout and stick sensitivity go with the controller.

### Two keyboards and mice

No controller? Both players can use their own keyboard and mouse.

1. Plug in both keyboards and both mice.
2. In **Options → SPLITSCREEN**, set **KEYBOARD AND MOUSE** to **BOTH PLAYERS**.
3. Start a level. Each half asks in turn: **PRESS ANY KEY ON YOUR KEYBOARD** and **CLICK YOUR MOUSE**. Player 1 goes first.

The mod remembers whose is whose. To choose again, use **WHOSE KEYBOARD: ASK AGAIN** on the same tab. Each player has
their own keybinds and mouse sensitivity. In menus both mice move the same pointer, because Windows has only one.

### Going down and coming back

```
 Player down ──► partner has 15 s to collect 200 blood ──┬─► revived next to partner, full health
                 (blood counts even at full health)       │
                                                          └─► time's up: back at the next checkpoint
 Both down   ──► restart from the last checkpoint, both alive
```

- A downed player's half shows their partner's view, with the revive meter and the time left on both halves.
- Blood counts toward the revive even when the living player is at full health.
- Difficulty, hard damage and the damage assist never change how much blood a revive needs.
- The amount of blood is a setting (**BLOOD TO REVIVE**, 25 to 500).

### Fights, checkpoints and level endings

- **Combat rooms** only lock and start once every living player is inside. The first one in finds the way forward
  shut, so nobody runs ahead alone, and the way in stays open for their partner.
- **Checkpoints** are taken by either player for both. A checkpoint restart brings both back.
- **Doors, secrets and level scripts** react to either player.
- **Cutscenes and boss intros** play full-screen, then the split comes back.
- **The level end** is reached when either player gets there. The results screen is full-screen and either player
  can continue.

<br>

## Settings

### Shared: the SPLITSCREEN tab

In **Options → SPLITSCREEN**, from the main menu or the pause menu. Both players share these, and they're saved in the
mod's own config file, never in the game's settings.

| Setting | Choices | Default | What it does |
|---|---|---|---|
| **SCREEN SPLIT** | Side by side / Top and bottom | Side by side | How the screen is divided. Changes instantly. |
| **KEYBOARD AND MOUSE** | Player 1 / Player 2 / Both players | Player 1 | Who gets the keyboard. The other player gets the controller. **Both players:** one keyboard and mouse each. |
| **WHOSE KEYBOARD** | Ask again | | With two keyboards, asks both players again which keyboard and mouse are theirs. |
| **ENEMY AND BOSS HEALTH** | Normal / Double | Normal | Double: every enemy and boss takes twice the damage to kill. |
| **BLOOD TO REVIVE** | 25 to 500 | 200 | Blood needed to bring a downed partner back within 15 seconds. |
| **PVP** | Off / On | Off | Your weapons hurt each other: shots, punches, explosions and projectiles. |
| **COINS TARGET PLAYERS** | Off / On | On | With PvP on, a coin with nothing else to hit can bounce a shot into the other player. |

### Per player

Each player has their own, saved separately:

- **Field of view**, **sensitivity** (mouse or stick), **invert look**, **camera tilt** and **screen shake**.
- **Controls:** keybinds for a keyboard player, button layout for a controller player.
- **V1 colours:** at any shop terminal, press **V1 Color**. It works like a weapon's colour window: presets
  (Standard, Crimson, Verdant, Gilded, Ivory) or custom paint, metal and light colours. Your partner sees them, and
  your own hands and punches wear them too.
- **Assists:** damage taken, infinite stamina, hard damage, weapon freshness and auto-aim are per player.
  **Game speed**, the **boss difficulty override** and **cheats** are shared, because they change the whole world.

Graphics, audio, gore and difficulty are shared (one PC, one world).

<br>

## Where it works

| Mode | Split-screen | Notes |
|---|:---:|---|
| **Campaign** | ✅ | Every level from the Prelude to Fraud, including secret, encore and Prime levels. |
| **Cyber Grind** | ✅ | One player down doesn't end the run, both down does. Each new wave is a checkpoint: a downed player comes back, and both are refilled. |
| **Sandbox** | ✅ | Each player has their own spawner arm. The spawn menu belongs to whoever opened it. |
| **2-S** | Single screen | It's a visual novel; there's no V1 to split. |
| **4-S platformer section** | Player 1 only | Player 2 sits it out and rejoins when it ends. |
| **Custom levels** (Angry Level Loader) | Single screen | Not supported yet. |

<br>

## Your save, leaderboards and Steam stats

> [!IMPORTANT]
> **While this mod is installed, nothing is sent to the Steam leaderboards and Steam stats aren't updated**, even in
> single-player. Disable the mod in r2modman (or launch the game from Steam directly) to submit scores again.

- **Ranks, unlocks, secrets and points save normally**, so you can P-rank with a friend and keep it.
- **Level times are not saved** from a split-screen run. Your best time stays what it was.
- **Your settings are safe:** split-screen settings live in the r2modman profile (`BepInEx\config`), never in the
  game's own settings files.

<br>

## Performance

Split-screen draws the world twice and runs a second player, so expect roughly **half your single-player frame
rate** at the same settings. Effort has gone into keeping that overhead down: the mod's own per-frame work is a
fraction of a millisecond, nothing is drawn for a downed player's half, and the type set-up that used to cause
mid-fight hitches now happens quietly while a level starts.

If big fights get heavy, the usual ULTRAKILL options help: lower resolution or pixelation, and **SIMPLIFY ENEMIES**.

<br>

## Known limitations

- **One clock:** a parry's freeze-frame (and any hit-stop) pauses both halves. The game has one clock, so this is how
  it works rather than a bug.
- **Some sounds** that the game plays outside its own sound mixer (mostly ambient loops) are heard from player 1's
  position.
- **Two controllers** aren't supported. At least one player uses a keyboard and mouse.
- **Two keyboards and mice** are new in 0.2.0. If a keyboard or mouse isn't recognised, please report which one it is.
- **PvP** is new and its balance is a first guess. The Jackhammer and the whiplash don't hit players.
- **Custom levels** don't split yet.
- Built for the current Steam version of ULTRAKILL. A big game update may break parts of it until the mod is updated.
  If a part fails to load, the rest keeps working and the log says what failed.

<br>

## FAQ

<details>
<summary><b>Can we play online?</b></summary>
<br>
No. This is local split-screen only: two people on one PC. The mod never connects to anything.
</details>

<details>
<summary><b>The screen doesn't split.</b></summary>
<br>

- Connect the controller **before** loading the level. With no controller, levels play as single-player, unless
  **KEYBOARD AND MOUSE** is set to **BOTH PLAYERS**.
- Split-screen only starts inside a level (campaign, Cyber Grind or Sandbox), never in menus.
- Check that the game sees the controller: it should move through the main menu.
- Make sure the mod is enabled in r2modman and that you launched with **Start modded**.

</details>

<details>
<summary><b>The wrong player is on the keyboard.</b></summary>
<br>
Options → SPLITSCREEN → KEYBOARD AND MOUSE. Changed from the pause menu, it applies when the menu closes.
</details>

<details>
<summary><b>Will it mess up my save or settings?</b></summary>
<br>
No. Progress saves the way the game saves it (except level times), and split-screen settings are kept in the mod's own
files in the r2modman profile. Remove the mod and the game is exactly as before.
</details>

<details>
<summary><b>Does it work with other mods?</b></summary>
<br>
It's used alongside Plugin Configurator without problems. Mods that change the player, the camera or the HUD may
clash, since split-screen duplicates all three. Custom levels from Angry Level Loader play single-screen for now.
</details>

<details>
<summary><b>Something broke. Where's the log?</b></summary>
<br>
In r2modman, click <b>Settings → Browse profile folder</b>, then open <code>BepInEx\LogOutput.log</code>. Lines from
this mod are marked <code>ULTRAKILL Split-Screen</code>. Attach the file when you report a problem.
</details>

<br>

## Uninstalling

Disable or remove the mod in r2modman. That's it: the mod never touches the game folder or game files, and every
change it makes lives in memory while the game runs. The game then runs as normal.

To also remove the mod's settings, delete `BepInEx\config\ultrakill.splitscreen.cfg` and the
`BepInEx\config\UltrakillSplitscreen` folder from the r2modman profile.

<br>

## For developers

<details>
<summary><b>How it works</b></summary>
<br>

ULTRAKILL is written for one player: about 130 of its files reach "the player" through global singletons (the
movement, the camera, the guns, the HUD...). Rewriting them isn't realistic, so the mod builds everything on one
idea: **"whose turn is it?"**

- At level start, player 1's V1 (body, camera rig, guns, arms and HUD) is cloned into player 2, with its own input
  and renderer.
- Before any game code runs on behalf of a player, every player singleton is pointed at that player's objects, then
  pointed back. Unity runs everything on one thread, so this is safe, and the switch is a handful of field writes.
- Who counts as "the player": a player's own objects act for that player; an enemy acts for the player it targets;
  something spawned (a rocket, a coin, an enemy shot) acts for whoever was current when it spawned; a trigger acts for
  the player who touched it.

All of it is done with in-memory [Harmony](https://github.com/pardeike/Harmony) patches. Places where the game
still assumes one player (the sound listener, checkpoints, doors, rooms, portals, menus...) each get their own
targeted patch, grouped by area in `src/Patches`.

</details>

<details>
<summary><b>Building from source</b></summary>
<br>

You need the [.NET SDK](https://dotnet.microsoft.com/download) (the plugin targets .NET Framework 4.7.2 through
reference assemblies, so no extra install is needed), ULTRAKILL, and an r2modman profile with BepInExPack.

```powershell
dotnet build UltrakillSplitscreen.csproj -c Release -p:UltrakillDir="<ULTRAKILL folder>" -p:ProfileDir="<r2modman profile folder>"
```

The game's DLLs are referenced where they're installed and never copied. The build installs the plugin into the
profile's `BepInEx\plugins\UltrakillSplitscreen` (close the game first, it locks the DLL); add `-p:NoInstall=true`
to only build.

| Folder | What's there |
|---|---|
| `src/Core` | The "current player" switch and the wrapper that runs game code as a player |
| `src/Split` | Split-screen itself: views, input, HUD, death and revive, rooms, portals, PvP, V1 colours... |
| `src/Patches` | Harmony patches, grouped by area (camera, input, HUD, weapons, enemies, death, level...) |
| `src/Blocks` | The leaderboard and Steam stats block |
| `src/Dev` | A test bridge for automated tests (off by default, listens on 127.0.0.1 only) |
| `tools` | Build script and the in-game test suites that drive the game through the test bridge |

</details>

<br>

## Credits

- **Logo art** by **dezalea** ([YouTube](https://www.youtube.com/@Dezaleaaa)).
- **[ULTRAKILL](https://store.steampowered.com/app/1229490/ULTRAKILL/)** by Arsenal Mechanics, published by New
  Blood Interactive. Buy it, it's incredible.
- [BepInEx](https://github.com/BepInEx/BepInEx) and [Harmony](https://github.com/pardeike/Harmony), which make
  mods like this possible.
- Built with the help of [Claude Code](https://claude.com/claude-code) (Anthropic).

<br>

## License

The mod's source code is released under the [MIT License](LICENSE): you're free to use, change and share it, as long
as the license and copyright notice come along.

The MIT License covers the code only:
- **The logo** (`docs/images/logo.png` and `docs/images/social-preview.png`) is by dezalea. All rights stay with her;
  ask her before reusing it.
- **The screenshots** show ULTRAKILL, whose content belongs to its owners.

<sub>ULTRACOUCH CO-OP is an unofficial fan-made mod. It is not affiliated with or endorsed by Arsenal Mechanics or New
Blood Interactive. ULTRAKILL and its characters belong to their owners. No game files are included in this
repository.</sub>
