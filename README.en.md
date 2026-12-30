# Gensou Enmachou (Enmacho)

<!-- zip:skip -->
[![tests](https://github.com/Mako-th/Enmacho/actions/workflows/tests.yml/badge.svg?branch=main)](https://github.com/Mako-th/Enmacho/actions/workflows/tests.yml)
<!-- /zip:skip -->

[日本語](./README.md)

<!-- zip:only
The screenshots are in the README on GitHub.
https://github.com/Mako-th/Enmacho
-->

An **unofficial** Windows tool that records and analyzes your plays and replays of Touhou Kaeizuka ~ Phantasmagoria of Flower View (PoFV, ver.1.50a).
It collects the matches you play and the replays you save, and shows things like your win rate in versus matches, how your score changed in score attack, and the field around the moment you were hit.
**It is not affiliated with ZUN or Team Shanghai Alice. Use it at your own risk.**

It is made and published by an individual as a Touhou Project fan work.
It does not include the game itself (`th09.exe`) or any game data.

This app is in beta.
I want to keep improving it toward the official release, so I would be glad to hear your feedback.
For the same reason, its features and design may change. Thank you for your understanding.
(To send feedback, use the contacts in "Reporting bugs".)

<!-- zip:skip -->
<img src="images/top_play_en.png" width="400" alt="The Play screen"> <img src="images/top_stats_en.png" width="400" alt="The stats of HiganRTool matches">
<img src="images/top_hitwindow_en.png" width="400" alt="The hit window screen"> <img src="images/top_trend_en.png" width="400" alt="The value trend screen">
<!-- /zip:skip -->


## Overview

### Features

**Recording**

- **Replay import**: Reads replay files and adds them to the list. The game does not need to be running.
- **Scan**: Makes the game play your imported replays one by one automatically and records the data of every frame. This takes time if you have many replays (about 2 hours for about 1,900 replays).
- **Monitor**: Records the matches you are playing in real time. They are kept even if you do not save a replay.
- **HiganRTool replays**: Replays saved automatically by the netplay tool HiganRTool go into the "Match (HiganRTool)" stats just by importing them.

**Analysis**

- **Stats**: Totals wins, losses, times, scores and so on by your character, the opponent's character and stage. For Match, there is a table of all character combinations, and you can also see the win rate of each character.
- **Value trend**: Shows how the score, the gauge and so on changed in each round as graphs.
- **Hit windows**: Replays the field before and after each hit (bullets, enemies, lasers, your path and items) frame by frame, so you can analyze it.
- **Stream panel**: A tall window for streaming that shows how your current play compares with your best and with the records you entered. OBS can capture it.

**Other**

- **日本語 / English**: You can switch the display language.
- **Automatic update**: Checks for a new version every time it starts, and updates if there is one.

### Requirements

- Windows (tested on Windows 11)
- Touhou Kaeizuka ~ Phantasmagoria of Flower View (ver.1.50a)

You can start PoFV from `th09.exe`, `vpatch.exe` or HiganRTool.


## Getting started

The first time, go through these steps in order.
The finer points are under "Features in detail" and "Settings".
**This tool backs up your save data and replays before the first scan, but always make your own backup of your save data and replays before using it. The developer cannot take responsibility for lost save data or replays.**

### 1. Install and start

1. Open the [Releases page on GitHub](https://github.com/Mako-th/Enmacho/releases) and download `Enmacho-vX.X.X.zip` from "Assets" of the version at the top (X.X.X is the version number).
2. Right-click the zip and choose "Extract All".
3. Move the `Enmacho` folder it creates to wherever you like (for example, `C:\Games\Enmacho\`).
4. Start `EnmaCho.exe` in it.

Do not put it under Program Files. Records cannot be written there.
All records and settings are kept inside this `Enmacho` folder.
`EnmaCho_drive.exe` and `EnmaCho_update.exe` are used by `EnmaCho.exe` in the background. You do not need to start them yourself.

If "Windows protected your PC" appears, press "More info", then "Run anyway".
Your antivirus software may also show a warning (see "Files loaded into the game").

### 2. First-time setup

The first time you start the tool, the "First-time setup" window appears.
Enter the game folder and your player name, and press "Save".

<!-- zip:skip -->
<img src="images/first_setup_en.png" width="520" alt="The First-time setup window">
<!-- /zip:skip -->

1. **Game folder**: Press "Select…" and choose the folder that contains `th09.exe`.
2. **Player name**: In the field below, enter the name you use when saving replays. It is used to tell which replays are yours.
   If you use only one name, you can type it and press "Save" right away. If you use several, enter them one at a time and press "Add". To take one back, select it in the list and press "Remove".
3. **Create and bulk register**: Creates the recording database, then imports the replays in the game folder (default: on).
   If you uncheck it, only the settings are saved. You can also import later (see "Importing replays").
4. **Save**: Saves the settings and closes the window. You can press it once both 1 and 2 are filled in.
5. **Later**: Closes the window without setting anything. The window appears at every start until the game folder is set.

When the import finishes, the list appears in the "Replay" tab.
The totals in the "Stats" tab are made from what the scan and the monitor recorded (HiganRTool netplay replays go into "Match (HiganRTool)" just by importing them).
You can change what you entered here at any time on the "Basic" tab of "Settings".

### 3. Scan your replays

A scan makes the game play the imported replays automatically and records them.
Stats, value trends and hit windows become available after a scan.
You cannot play PoFV during a scan. You can also split it into several scans.
If you have no saved replays yet, skip this step and start with "Monitor" in "5. Everyday use".

1. Start PoFV in windowed mode and leave it on the title screen.
2. Press "Scan" at the top right. "Target folders" already contains the folders imported in the first-time setup.
   If there are many replays, enter a number such as `5` in "Maximum number of targets" to try just that many.
3. Press "Prepare scan". Replays that are not imported yet are imported automatically, and the "Scan plan" window shows the number of replays and the estimated time.
4. Check the number and the time, and press "Start scan" in the "Scan plan" window. A result window appears when it finishes.

A scan puts a heavy load on the PC, so avoid demanding work such as other games or video editing while it runs (see "While scanning").
Even if you stop partway, the next scan continues with the rest.
The field at the moment of each hit (hit windows) is recorded too. If you do not need it, turn off "Capture hit windows" on the "Hit windows" tab of "Settings" (see "Disk space").
Replays saved by HiganRTool are scanned too. To leave them out, clear "Also scan HiganRTool replays" in the scan window (see "Scan options").

### 4. View your records

Switch the view with the tabs at the top left.

- **"Stats" tab**: Totals of wins, losses, times and scores. Choose a section such as "Story/Extra" or "Match (vs CPU)" at the top, and press a row to go into a finer breakdown.
- **"Replay" tab**: Press a row to open its details. "Value trend" shows graphs, and "Hit windows" shows the field before and after each hit.

### 5. Everyday use

- **To record your current play in the database**: Turn on "Monitor" in the top bar and play PoFV. Your matches are recorded even if you do not save a replay.
- **To record replays in the database**: Press "Reload" in the top bar to add it to the list.
  If you also want Story / Extra stats, value trends and hit windows, run a scan (a scan imports new replays too, so you do not need to press "Reload" first).

Settings can start the monitor and import replays automatically (see "Monitoring" and "Importing automatically").


## Features in detail

### Ways to record

There are three ways to record.
What you can see depends on which one you use.

| Way | What is recorded | What you can see | PoFV |
|---|---|---|---|
| Import | The contents of the replay file (mode, characters, difficulty, score and so on) | The list of replays | Not needed |
| Scan | The data of every frame while the replay is played | The above, plus stats, value trends, hit windows and history | Start it first |
| Monitor | The data of every frame of the match you are playing now | Same as above | Play it |

HiganRTool netplay replays carry a match summary at the end of the file, so they go into the "Match (HiganRTool)" stats just by importing them, without a scan.

### Top bar

<!-- zip:skip -->
<img src="images/topbar_en.png" width="800" alt="The top bar">
<!-- /zip:skip -->

1. **Monitor**: Turns recording of the matches you play on and off.
2. **Stream panel**: Opens and closes the window for streaming.
3. **Reload**: Imports new replays and refreshes the display (see "Importing replays").
4. **Scan**: Opens the scan window.
5. **Settings**: Opens the settings.

### The scan window

Open it with "Scan" in the top bar.

<!-- zip:skip -->
<img src="images/scan_form_en.png" width="700" alt="The scan window">
<!-- /zip:skip -->

1. **Run mode**: The kind of scan (see "Run modes").
2. **Target folders**: The list of folders to import and scan.
3. **Add… / Remove / Remove all**: Add folders to the list or remove them.
4. **Filters**: Mode, match type, difficulty and character narrow down the replays to scan.
5. **Check row**: Sets the finer conditions of the scan, such as whether to scan only your own replays (see "Scan options").
6. **Prepare scan**: Opens the "Scan plan" window.

The "Scan plan" window first imports the replays that are not imported yet, then shows the number of replays to scan, the estimated time and the conditions of the scan.
Press "Start scan" there to start the scan. "Cancel" takes you back to the scan window (the imported replays are kept).

### Importing replays

Press "Reload" in the top bar to import the new replays in the target folders.
When it finishes, the count appears in the top bar and the replays are listed in the "Replay" tab.
During a scan, nothing is imported (only the display is refreshed).

The target folders already contain the folders imported in the first-time setup. To add more:

1. Press "Scan" in the top bar to open the scan window.
2. Press "Add…" under "Target folders" and choose the folder with your replays (you can add more than one).
3. Close the scan window and press "Reload".

The chosen folders are kept for the next start.
You can also register folders other than the ones PoFV saves its replays in.

#### Where replays are

| Replays | Folder |
|---|---|
| Saved in PoFV | `replay` in the PoFV folder |
| Saved automatically by HiganRTool | `Replay_HiganRTool` in the PoFV folder |
| When PoFV is installed under Program Files | The folder with the same name under `%LOCALAPPDATA%\VirtualStore\` |

If you choose a folder anywhere else, "Add it to the additional locations too, and then select it?" appears.
Press "Add" to select it (see "Replay folders").

#### How importing works

- All files inside the target folders are read, including those in subfolders. Check "Top level of folders only" to read only the top level.
- The same replay is never registered twice. Files with the same contents count as one replay, even in different folders.
- From the second time on, files that have not changed since last time are skipped, so it finishes quickly.
- If you change your names in Settings, press "Reload". Whether each replay is yours is then checked again, including for replays that are already imported.
- If you import replays repaired with HiganRTool's replay repair tool (the `fix_replay` folder), the list and scans use them instead of the originals. " (repaired)" is added to their kind.

#### Importing automatically

You can turn on these two on the "Basic" tab of "Settings" (both are off by default).

- **Turn Replay save watching on and off together with monitoring**: Imports replays right away when you save them while monitoring.
- **Register new replays automatically at startup**: Imports the new replays in the target folders every time the tool starts.

### Scanning

A scan makes the game play the imported replays automatically and records the data of every frame.
The steps are in "3. Scan your replays" under "Getting started".

#### Before you start

Only during a scan, this tool itself raises the FPS of the game. You do not need to change the speed settings in `vpatch.ini` or `HiganRTool.ini`.
The game returns to its usual speed when the scan ends.
If the target folders contain replays that are not imported yet, they are imported before the scan.
If the monitor is running, it is stopped before the scan starts (the monitor and a scan cannot run at the same time).

#### Scan speed

By default, the game's sound and drawing are stopped and replays are played as fast as the PC can go.
On the developer's PC this is about 11,300 frames per second (about 188 times normal speed), and scanning about 1,900 replays (about 256 hours of play) took about 1 hour 50 minutes.
You can change the speed in the scan window. The change applies only to that scan.
To use the same values every time, change the initial values on the "Scan" tab of "Settings".

- **Stop the game's sound and drawing during a scan**: Turn it off to watch the playback while scanning. The same replays are then expected to take about 26 hours (with the default limit of 600fps). Keep it on when you scan a large number of replays for the first time.
- **Speed limit (fps)**: The most frames to play per second (60 = normal speed, 0 = no limit). To reduce the load on the PC, set a value such as `6000`.
  The default is 0 when the check above is on and 600 (10 times normal speed) when it is off. The value switches when you change the check.

#### The top bar during a scan

<!-- zip:skip -->
<img src="images/topbar_scan_en.png" width="480" alt="The top bar during a scan">
<!-- /zip:skip -->

1. **Monitor**: Cannot be pressed during a scan.
2. **Stream panel**: Can be opened and closed during a scan.
3. **Progress**: The number of the current replay and the number of targets.
4. **Stop**: Stops the scan.

#### While scanning

- Do not operate or exit the game. This tool blocks keyboard and gamepad input to the game during a scan.
- Do not drag the game window. The game stops while you drag it.
- Do not turn off your display. The game may exit if the screen goes off.
  This tool keeps the screen and the PC awake, only during the scan.
- A scan puts a heavy load on the PC. Avoid demanding work such as other games or video editing.
- The game screen looks frozen until the scan ends. This is not a fault: drawing is stopped to make the scan faster.
  To watch the playback, turn off "Stop the game's sound and drawing during a scan" in the scan window.
- Neither sound effects nor music play.
- The game window does not need to be in front. In windowed mode, you can do light work while you wait.

#### Stopping partway

Press "Stop" in the top bar.
The replay being played is not recorded, and only what has finished is kept.
How to continue depends on the run mode.

- Add scan: Start it again, and it continues with the rest.
- Rescan: The next one starts over from the beginning.
- Reset scan results: Continue with the rest using "Add scan" (running the reset again erases the scan results again).
- New scan: A stopped scan does not swap in its records, so the next one starts over from the beginning.

After you stop it, this tool returns the game to the title screen and cleans up before it ends.
If "手動でタイトルへ戻してください" (return to the title screen by hand) appears, return the game to the title screen yourself.
If it has not ended after 120 seconds, the scan process is ended by force.

#### Scan results

A result window appears when the scan ends.

- **Targets, Recorded, Empty, Failed, Unprocessed**: The number of replays in each.
  "Mismatched" is the number of replays that were recorded but could not be matched with the original replay.
- **Time taken and Stop reason**: How long it took, and the reason if it stopped partway.
- **Save data comparison**: Whether the save data changed between before and after the scan (see "Save data backups").
- **Replays that could not be recorded**: The number of failed, empty and mismatched replays. Which replays they are is in the log, which you can open with "Open the log folder".
- **Replays with incomplete hit windows**: The number of replays where the PC could not keep up and part of the hit windows was not recorded. Everything else was recorded. It is not shown when there are none.

#### Run modes

Usually the default, "Add scan", is all you need.
The other three erase or replace records, so what will be erased is shown before they start.

| Run mode | Replays scanned | Records erased |
|---|---|---|
| Add scan (unscanned replays only) (default) | Those not scanned yet | None (except for the replacement described below) |
| Rescan (overwrite scanned replays too) | All, including those already scanned | The previous results of the replays scanned again |
| Reset scan results (keep real plays) | All | All scan results |
| New scan (rebuild the DB; real plays are erased too) | All, starting over from the import | All records, including the plays recorded by the monitor |

Scanning a saved replay replaces the live-play record of the same match with the scan record.
If it cannot be confirmed to be the same match, the live-play record is kept.
If a scan record turns out to be incomplete, it is not used and the previous record is kept. The next scan includes that replay again.

"Reset scan results" and "New scan" erase the whole record, even if you filter by folder or character.
The scan results of HiganRTool and thprac replays are erased too, but only the kinds whose boxes are checked are scanned again (see "Scan options").
"New scan" swaps in the new records only when it runs to the end. If you stop it or it fails, the previous records stay as they were.
After the swap, it cannot be undone. If you want to keep the old records, check "Make a backup before running" (this uses disk space).

#### Scan options

You can change these conditions in the scan window.
The target folders and "Top level of folders only" are kept for the next time.
Items that are also on the "Scan" tab of "Settings" start with the values set there. Changes made in the scan window apply only to that scan.

- **Own replays only**: Leaves out other people's replays.
- **Top level of folders only**: Imports and scans only the replays at the top level of the target folders.
- **Also scan HiganRTool replays** / **Also scan thprac replays**: By default HiganRTool replays are scanned and thprac replays are not (thprac is a practice tool).
  Playing a practice replay that starts partway through the stages can crash the game, and the scan stops there.
- **Do not scan unrepaired replays saved with HiganRTool v1.0.0 or earlier**: These old replays can go out of sync when played back, so they are not scanned by default. They can be scanned after you fix them with the replay repair tool and import them.
- **Back up the save data before and after the scan and compare**: See "Save data backups".
- **Make a backup before running**: Backs up the records before the scan (see "Record backups").
- **Delete the previous backup**: Deletes the previous backup after "Make a backup before running" has made a new one.
- **Stop the game's sound and drawing during a scan** / **Speed limit (fps)**: See "Scan speed".
- **Hit windows follow the settings**: Uses the "Hit windows" tab of "Settings". Uncheck it to use the values in the scan window.
- **Minimum stages**: Leaves out replays that reached fewer stages than this.
- **Maximum number of targets** / **Total time limit (minutes)**: The most replays and the longest time for one scan.
  Leave both empty for "New scan". With a maximum number, your records are replaced by records of only that many replays. If the time limit is reached, the results are not applied.
- **Order**: Choose from id (fixed order), size (smallest first) and mtime (oldest modification first).
- **Skip Layer 0 at or above this version**: Layer 0 is the per-frame data. This leaves out replays already recorded in this format number or later. Usually leave it empty.

### Monitoring

1. Press "Monitor" in the top bar. When the mark on the left turns into a red circle, it is monitoring. Recording starts when a match starts.
2. Play PoFV (it may already be running before you start the monitor).
3. To stop, press "Monitor" again.

The numbers during play appear in the "Play" tab, and finished matches appear in the "History" tab.
If you stop the monitor before even one round has finished, that match is not kept.
While this tool's window is in front, the F9 key also turns it on and off.

If you turn on "Turn monitoring on and off automatically (detects PoFV)" on the "Basic" tab of "Settings", this tool waits for PoFV as long as it is open, and starts recording when it finds it.
During that time, the "Monitor" button and the F9 key cannot turn it on or off. To stop it, uncheck the setting, press "Save", and then press "Monitor".

You can also monitor netplay with HiganRTool.
Those matches go into the "Match (HiganRTool)" stats once you import the saved replays.
Until then, this tool cannot tell which side was yours, so they are not counted in the stats (they do appear in "History").

### Stats

Totals your records by your character, the opponent's character, stage and so on.
By default, only your own plays and your own replays are counted.

<!-- zip:skip -->
<img src="images/stats_en.png" width="800" alt="How to read the Stats tab">
<!-- /zip:skip -->

1. **Sections**: Switch between Story/Extra, Match (vs CPU), Match (Local), Match (Adonis) and Match (HiganRTool). Adonis (adonis2) and HiganRTool are netplay tools.
2. **Filters**: Narrow down by your character and the opponent's character.
3. **Back / forward**: Move between the places you have viewed. The back and forward buttons of the mouse also work. The Backspace key goes up one level.
4. **Per-character records / Include other people's replays**: "Per-character records" opens the records of each character in Story / Extra.
   Check "Include other people's replays" to count other people's replays too.
5. **Summary cards**: Counts, best, average, worst and so on.
6. **Breakdown table**: Press a row to go into a finer breakdown, such as by stage or opponent's character.
   If the same opponent was recorded under different names, right-click their row and choose "Merge with other names" to count them as one person.
   The list can be sorted by name or by number of matches. Names that are already merged are shown in a different color.
   You can choose any display name, and change it or unmerge the names later.
7. **About the numbers on this screen**: Shows what the numbers mean and how they are counted.

In the Match sections, you can open "All combinations" (the numbers in the picture are samples).

<!-- zip:skip -->
<img src="images/stats_matrix_en.png" width="800" alt="How to read the all-combinations table">
<!-- /zip:skip -->

1. **All combinations**: Press to open or close the table.
2. **Table**: Rows are your character, columns are the opponent's character, and each cell shows "wins / matches". Press a row header, a column header or a cell to filter by that combination. Against the CPU, combinations you have won at least once are colored, and combinations you have played but not won yet are outlined.

- At the bottom of the breakdown, you get a list of single records. For Story / Extra, press a row to open its details.
- In the Match list, the color of a character shows the side (blue for 1P, orange for 2P). ● marks the character you used in your own plays.
- Among HiganRTool replays, matches you watched as a spectator and matches that ended partway are not counted.
- HiganRTool replays judged to be other people's are counted only when "Include other people's replays" is checked.

### Replay

The list of imported replays.

<!-- zip:skip -->
<img src="images/replay_list_en.png" width="800" alt="How to read the Replay tab">
<!-- /zip:skip -->

1. **Story / Extra and Match**: Switch the list.
2. **Filters**: Narrow down by difficulty, character and so on. "Reset filters" shows everything again.
3. **Checks**: Use them to work on several rows at once. The check in the header selects all the rows shown.
4. **Column headers**: Press one to sort.
5. **Rows**: Press one to open its details ("Overview", "Value trend", "Hit windows" and "File locations"). "●" on the left marks your own replays.
6. **Number of checked rows**: "Clear checks" clears them all.

Right-click a row for these actions.
If any rows are checked, the action applies to all of them.

| Action | What it does |
|---|---|
| Delete record | Deletes the record. The replay file is kept. If you choose "Delete, and exclude it from future bulk registrations", it is not imported again |
| Delete hit windows only | Deletes only the hit windows, to save disk space |
| Mark as mine / Not mine / Back to automatic / Mine as 1P / Mine as 2P | Sets by hand whether the replay is yours |
| Show in Explorer | Opens the folder that contains the replay file |

### Value trend

"Value trend" in the replay details shows how the score, the gauge and so on changed as graphs.

<!-- zip:skip -->
<img src="images/trend_en.png" width="800" alt="How to read the value trend">
<!-- /zip:skip -->

1. **Rounds**: Switch the round shown.
2. **Overlay / Stack / Single**: Change how the graphs are arranged.
3. **Color**: Choose whether to color the lines by player or by item. "Overlay" always colors by item, with solid lines for 1P and dashed lines for 2P.
4. **Match information**: Mode, rank, stage, characters, the number of card attacks and so on.
5. **Item list**: The checked items are shown in the graphs. The left column is 1P and the right column is 2P.
6. **Graphs**: The horizontal axis is the time in the round, and the vertical axis is the value. The marks at the top and the vertical lines show when the events chosen under "Markers" in the list happened (only hits at first).
7. **Bands**: The periods of bosses, C2, C3 and the CPU's state. C2 and C3 are level 2 and level 3 card attacks.

The score line does not include the clear bonus.
The amount of the clear bonus is shown above the graph.

### Hit windows

"Hit windows" in the replay details lets you replay the field before and after each hit.
Press a round row in the "Overview" to open the hit windows of that round.

<!-- zip:skip -->
<img src="images/hitwindow_en.png" width="800" alt="How to read the hit window">
<!-- /zip:skip -->

1. **Field of the side that was hit**: Draws bullets, enemies, lasers, the player's path and items.
2. **Field of the other side**: The opponent's side at the same moment.
3. **Previous hit / Next hit**: Move to another hit in the same match.
4. **Play, stop and seek bar**: Play the time around the hit. Press ■ to stop playing and go back to the start point (by default, the beginning of the hit window).
5. **Event strip**: Marks the moments of card attacks, boss attacks, hits, gauge recovery and so on.
6. **Graphs**: How the gauge, the spell points, the number of bullets and so on changed. The vertical line is the current moment.
7. **Table for this hit**: What hit you and how certain that is, and the situation just before the hit. How things are counted is in "How to read this" below the table.

| Key | Action |
|---|---|
| Space | Play / stop |
| ← / → | Back / forward one frame (10 frames with Shift) |
| Home | Go to the start of the hit window |
| H | Go to the moment of the hit |
| Esc | Stop playing and go to the start point |
| − / + | Slower / faster playback |

"Start point" can be "Window start" (default) or "Hit".

### History

The list of matches recorded by scans and the monitor.
Switch with "Live play", "Replay playback" and "All" at the top.

- Right-click a row and choose "Open details" to open its details.
- To choose the rows to delete, hold Ctrl or Shift and click them. Then press the Delete key (you can also right-click).
- A match that the monitor is recording cannot be deleted. Stop the monitor first.
- If you delete a match recorded by a scan, its replay becomes a target of the next "Add scan" again.
- "Result" is the stage and round reached for Story / Extra (such as `S9R2`), and the winning side and the number of rounds for Match (such as `2P 2-1`).
- Check "Only those not in the Replay tab" to show only matches that are not in the "Replay" tab (such as plays whose replay you did not save).

### Play

Shows the numbers of the match being monitored as you play.
You can choose what is shown with "Items shown in the Play tab" on the "Stats" tab of "Settings".

### Stream panel

"Stream panel" in the top bar opens a tall window for streaming.

<!-- zip:skip -->
<img src="images/stream_panel_en.png" width="240" alt="How to read the stream panel">
<!-- /zip:skip -->

1. **Current match**: Mode, difficulty and your character, and whether it is a live play or replay playback.
2. **Stages and rounds**: The time and score of each round, and the score gained in that round (Diff).
3. **SB / PB / Target / WR**: Your segment best (SB), your best run (PB), your target (Target) and the world record (WR), and the difference from the current value.
4. **Lines at the end**: The saved replay, and whether the run was cleared or aborted.

Enter the Target and WR values on the "Targets" tab of "Settings" (see "Settings").

**Capturing with OBS**

1. Add a "Window Capture" source.
2. Choose the "Stream panel" window ("配信パネル" on the Japanese screen).

- It can be captured even when other windows cover it.
- Right-click the window to change the items shown, the background color and the text size. The background colors include green and magenta for chroma key.
- "Move off-screen" in the right-click menu moves the window out of sight while OBS keeps showing it. To bring it back, press "Stream panel" in the top bar.
- The size and position when you close the window are remembered and used the next time you open it.
- Do not use "Always on top" together with exclusive fullscreen. It can freeze the whole of Windows.

### Updating

Every time it starts, the tool checks whether there is a new version.
If there is, "A new version is available. Update now?" appears.
Press "Yes" to replace the files and reopen the tool with the new version.
Your records and settings are kept.

If it does not work, update by following [UPDATE.md](UPDATE.md).


## Settings

Open them with "Settings" in the top bar.
Press "Save" after you change something.

Some changes do not take effect right away.

| What you changed | When it takes effect |
|---|---|
| Display language, stats sections and table columns | The next time you start the tool |
| Folders | The next time you start monitoring, importing or scanning |
| Hit windows | The next time you start monitoring (for scans, from the next scan) |
| The initial values on the "Scan" tab | The next time you open the scan window |
| Your names, your folders | From newly imported replays. For replays already imported, when you press "Reload" |

### The "Basic" tab

| Item | Default | Description |
|---|---|---|
| Display language | Auto (OS language) | The language of the screens. Auto follows the Windows display language (English unless it is Japanese) |
| Turn monitoring on and off automatically (detects PoFV) | Off | Starts recording automatically when PoFV is found (see "Monitoring") |
| Turn Replay save watching on and off together with monitoring | Off | See "Importing automatically" |
| Also record replay playback | Off | Replays you play in the game while monitoring are also kept in the history |
| Register new replays automatically at startup | Off | See "Importing automatically" |
| Keep detailed logs | Off | Also writes the fine-grained progress of scans to the log. Use it to look into a problem. The "Open the log folder" button next to it opens the folder |
| Replays excluded from registration | | The list of replays for which you chose "Delete, and exclude it from future bulk registrations" |

To register an excluded replay again, press "Remove" and then "Save". It is registered at the next import.
Its scan records do not come back, so scan it again.

#### Your names

Whether a replay is yours is decided by the name on the replay.
Only your own replays are counted in the stats, so register all the names you use.

<!-- zip:skip -->
<img src="images/settings_names_en.png" width="500" alt="Your names in Settings">
<!-- /zip:skip -->

1. **List of your names**: Select one and press "Remove" to take it off the list.
2. **Name field**: Enter a name and press "Add" to add it to the list.
3. **Match upper and lower case separately**: When checked, upper and lower case letters are treated as different.

A replay is yours if a registered name is contained in the replay's name ("mako" also matches "mako@th").
Be careful with names that are too short, because they also match other people's replays.

#### Replay folders

Only replays in the places you set here can be imported and scanned.

<!-- zip:skip -->
<img src="images/settings_folders_en.png" width="500" alt="Replay folders in Settings">
<!-- /zip:skip -->

1. **Game folder**: The folder that contains `th09.exe`. If it is empty, it is set automatically to the folder of the PoFV that the monitor finds.
2. **User data**: The folder Windows creates when PoFV is installed under Program Files. It is decided automatically from the game folder.
3. **Additional locations**: If you keep replays somewhere else, add the folder with "Add…".
4. **Your folders**: Replays in these folders are treated as yours even if the name does not match. Leave it empty if you do not need it.

If you have changed HiganRTool or adonis2 to save replays outside the PoFV folder, add that folder to "Additional locations".

### The "Scan" tab

These are the initial values of the scan window. Changes made in the scan window are not saved here.

| Item | Default | Description |
|---|---|---|
| Also scan HiganRTool replays | On | See "Scan options" |
| Also scan thprac replays | Off | See "Scan options" |
| Do not scan unrepaired replays saved with HiganRTool v1.0.0 or earlier | On | Old replays not fixed with the repair tool are not scanned (only when "Also scan HiganRTool replays" is on) |
| Stop the game's sound and drawing during a scan | On | Makes scans much faster (see "Scan speed") |
| Scan speed limit (normal) | 600 | The limit when sound and drawing are not stopped, in fps. 0 means no limit |
| Scan speed limit (sound and drawing stopped) | 0 | The limit when sound and drawing are stopped. The unit and the meaning of 0 are the same as above |
| Back up the save data before and after the scan and compare | On | See "Save data backups" |
| Keep only one complete backup (incomplete backups are deleted) | On | Deletes old backups when a new one is made (see "Record backups") |
| Backups | | The list of record backups. You can select one and delete it |

### The "Hit windows" tab

| Item | Default | Description |
|---|---|---|
| Capture hit windows | On | Records hit windows during scans and monitoring (see "Disk space") |
| Also use quick card attacks as hit window starting points | On | Records the time around quick card attacks (card attacks released at once with the Bomb button) even if you were not hit |
| Hit window before (ticks) | 300 | How many ticks before the hit to record from. Enter 60 to 600 |
| Hit window after (ticks) | 120 | How many ticks after the hit to record to. Enter 61 to 300 |
| Modes to capture hit windows in | All on | Choose the modes to record |

A tick is one frame of the game (60 ticks are about 1 second).
Frames where the side that was hit is frozen by a cut-in or a time stop are not counted.
Only Sakuya can move during a time stop, so when Sakuya is hit, frames during a time stop are counted too.
For a scan, uncheck "Hit windows follow the settings" in the scan window to use different values for that scan only.

### The "History" tab

| Item | Default | Description |
|---|---|---|
| Aborted / replay entries kept by history cleanup | 30 | How many matches that ended partway and replay playbacks to keep, newest first |
| Completed-run entries kept by history cleanup | No limit | How many matches played to the end to keep, newest first |

Saving the settings alone does not delete any history. Old entries are deleted when you press "Tidy history" in the "History" tab, after a confirmation.
Matches that contain your best records and matches recorded by a scan are not deleted.

### The "Stats" tab

| Item | Default | Description |
|---|---|---|
| Sections shown in Stats | All shown | The sections shown in the "Stats" tab. Select at least one |
| Items shown in the Play tab | All shown | Choose which of SB, PB, Target and WR to show in the "Play" tab |
| Summary cards and breakdown table columns (order, visibility, dividers) | | Changes the order and visibility of the numbers in the "Stats" tab. "Reset this page to default" puts them back |

### The "Stream" tab

| Item | Default | Description |
|---|---|---|
| Items shown in the stream panel | All shown | Choose which of SB, PB, Target and WR to show in the stream panel |
| Window width (px) / Window height (px) | 480 / 1080 | The size of the stream panel |
| Text size (scale) | 1.5 | Enter 0.6 to 3.0 |
| Background color | Black | Choose from black, dark navy, green (chroma key) and magenta (chroma key) |
| Always on top | Off | Do not use it together with exclusive fullscreen. It can freeze the whole of Windows |
| Borderless (drag to move) | Off | Removes the window frame |

Everything except the items shown can also be changed by right-clicking the stream panel. Whichever you save last is used.

### The "Targets" tab

Enter the Target and WR values shown in the stream panel and the "Play" tab.

1. Choose the mode, difficulty, your character and stage.
2. Enter a value for each round. A blank field is shown as "—".

- For Story / Extra, enter the score without the clear bonus.
  If you also enter "Stage clear bonus", the sum appears under the row.
- For Match, enter the time in seconds.


## Managing your records

### Where records are kept

All files this tool creates are inside the `Enmacho` folder (the Windows temporary folder is also used, but only during an update).

| File / folder | Contents | If you delete it |
|---|---|---|
| `data\th09_tracker.sqlite3` | The records of replays, plays and stats | All records are lost |
| `data\layer0\th09_ticks.db` | The per-frame data and hit windows | Value trends and hit windows are lost |
| `data\th09_tracker.scanning_<date and time>.sqlite3` and `data\layer0\th09_ticks.scanning_<date and time>.db` | The results of a "New scan" that were not applied | Only those results are lost |
| `data\layer0\layer0_swap_journal.txt` | The record of the file swap of a "New scan" (it remains only if the swap was interrupted) | Do not delete it. It is used to restore the files at the next start |
| `EnmaCho.ini` | The settings | The settings go back to the defaults |
| `data\backup\` | Record backups | Only the backups are lost |
| `data\save_backup\` | Backups of the PoFV save data | Only the backups are lost |
| `data\logs\` | Logs, the record of a crash (`crash.log`) and the update log (`update.log`) | No problem |
| `update_backup\` | The files from before an update | No problem (but do not delete `update_backup\` while `update_pending.txt` exists) |

Before you delete or copy files, stop the monitor and any scan, and close this tool.

### Disk space

Measured on the developer's records (1,677 replays, about 228 hours, with hit windows).

| | Total | Per replay | Per hour |
|---|---:|---:|---:|
| All | 1.0GB | 0.62MB | 4.6MB |
| Hit windows | 0.57GB | 0.34MB | 2.5MB |
| Per-frame data | 0.33GB | 0.20MB | 1.5MB |
| Record DB | 0.09GB | 0.05MB | 0.4MB |

You can reduce the space in these ways.

- **Delete hit windows you do not need**: Select rows in the "Replay" tab and choose "Delete hit windows only" from the right-click menu.
  The file is then compacted, which can take several minutes. While monitoring, or when the free space is less than twice the size of `th09_ticks.db`, the hit windows are deleted but the file size does not change.
- **Stop recording hit windows from now on**: Turn off "Capture hit windows" on the "Hit windows" tab of "Settings".
- **Delete old backups**: See "Record backups" and "Save data backups".

### Record backups

If you check "Make a backup before running" (default: off) in the scan window, the records are copied to `data\backup\scan_<date and time>\` before the scan.
A backup is about the same size as `th09_ticks.db`.

By default, when a new backup is made, the old ones are deleted and only one is kept.
To keep them all, uncheck "Delete the previous backup" in the scan window (you can change its initial value with "Keep only one complete backup (incomplete backups are deleted)" on the "Scan" tab of "Settings").
You can also select and delete them in the "Backups" list on the same "Scan" tab.

**Restoring from a backup**

1. Stop the monitor and any scan, and close this tool.
2. Check that the `data\backup\scan_<date and time>\` you want to restore has these three. If any is missing, the backup is incomplete, so do not use it.
   - `th09_scan_backup.txt`
   - `main\th09_tracker.sqlite3`
   - `layer0\th09_ticks.db`
3. Copy `main\th09_tracker.sqlite3` into `data\`, overwriting the file.
4. Copy `layer0\th09_ticks.db` into `data\layer0\`, overwriting the file.
5. If there are files ending in `-wal` or `-shm` where you copied them (such as `th09_tracker.sqlite3-wal`), delete them.

Always restore both 3 and 4 from the same backup.
Records made after the backup are lost. If you also want to keep your current records, copy the whole `Enmacho` folder first.

### Save data backups

A scan runs the game automatically, so just in case, the PoFV save data is backed up to `data\save_backup\<date>\` (from the second time on the same day, `<date>_<time>\`).
When the scan ends, the backup is compared with the current save data, and "Save data comparison" in the result window shows how many files were changed, added and removed.
The game itself rewrites `score.dat`, `th09.cfg`, `log.txt` and so on, so they may appear as "changed".

- With "Add scan", it is made only the first time. With the other run modes, it is made every time.
- What is copied is the save data, settings, replays, screenshots and so on. The files of the game itself are not included.
- On the developer's PC, one backup was about 95MB (1,977 files). When you no longer need one, you may delete its dated folder.
- If you do not want the backup and comparison, uncheck "Back up the save data before and after the scan and compare" in the scan window.

### Moving Enmacho to another place (or another PC)

1. Stop the monitor and any scan, and close this tool and PoFV.
2. Move the whole `Enmacho` folder. Your records and settings move with it.
3. If you move to another PC, move your replay files too (they are not in the `Enmacho` folder).
4. Choose the folders on the "Basic" tab of "Settings" and the "Target folders" in the scan window again.
5. Press "Reload" to register the new location of the replays.

### Uninstalling

1. Stop the monitor and any scan, and close this tool and PoFV.
2. If this tool has ever crashed during a scan, start `EnmaCho.exe` once and close it. This puts back the replay in slot 25 that was moved aside for the scan (see "How game files are handled").
3. Delete the whole `Enmacho` folder. Nothing is written to the registry.


## Troubleshooting

### Reporting bugs

Please tell the developer about bugs.
You can use GitHub Issues, Twitter (reply directly to @Sinus_lunicus_) or Discord (message makocchan. directly).
It helps a lot if you attach the `data\logs` folder as a zip. You can open the folder with "Open the log folder" on the "Basic" tab of the settings.
The logs contain the versions of this tool and Windows, error details, and the names of files and folders. Your Windows user name in paths is hidden (your user folder is written as `%USERPROFILE%`).
Logs from the last 7 days are kept, and older ones are deleted when the tool starts. The oldest logs are also deleted when the total exceeds about 20 MB, so make the zip and send it soon after a problem happens.

### Scans do not start or stop partway

When a scan or the monitor stops partway, the reason appears in the top bar.
Some reasons are shown in Japanese even on the English screen. They are quoted in Japanese below, with their meaning in parentheses.

| Message or what happened | What to do |
|---|---|
| "th09.exeが見つかりません。ゲームを起動してください。" (th09.exe was not found; start the game) | Start PoFV, then start the scan again |
| "ゲームのreplayフォルダが見つかりません。" (the game's replay folder was not found) | Choose the "Game folder" on the "Basic" tab of "Settings" |
| "GUIの「監視」をOFFにするか、走査を止めてから実行してください。" (turn off "Monitor" or stop the scan first) | Check that you do not have two copies of this tool open, stop the other monitor or scan, and start again |
| "No folder is selected." | Choose a folder under "Target folders" in the scan window |
| "Folders outside the "Replay folders" in Settings (…) are selected" | Remove the folder from "Target folders", or add it to "Additional locations" in "Settings" |
| "The scan was not started because there are N unregistered replays." | New replays were added while the scan was being prepared. Press "Prepare scan" again to import them and show the scan plan |
| "The scan was not started because the save data could not be backed up." | If there is not enough free space, delete old folders in `data\save_backup\` |
| "エラー: 設定のゲームのフォルダ（…）のth09.exeが動いていません。動いているのは別のフォルダのth09.exeです（…）。" (the th09.exe in the game folder in Settings is not running; the one running is in another folder) | Change the "Game folder" in "Settings" to the folder of the PoFV that is running |
| "エラー: 走査を速くする準備ができません（…）。" (could not get ready to speed up the scan) | Exit PoFV, start it again, then start the scan again |
| "The game has exited (it may have crashed)" | Start PoFV again and start the scan again (what has finished is kept) |
| It stopped with "タイトルへ戻れない" (could not get back to the title screen) | Return the game to the title screen by hand, then start the scan again |
| It ended with 0 targets | See "Breakdown of 0 targets" in the top bar. Replays that are already scanned are not targets of "Add scan" |
| Scans are slow | In the scan window, check that "Stop the game's sound and drawing during a scan" is on, and check the speed limit |
| The scan slows down now and then | When the PC cannot keep up, this tool returns to normal speed until it catches up. The replays are still recorded, but closing other software makes the scan finish sooner |
| "Replays with incomplete hit windows" appears in the results | Close other software, then run "Rescan" on that replay. Which replay it is is in the log, which you can open with "Open the log folder" |

### Records do not appear

| What happened | What to do |
|---|---|
| Nothing appears in the stats | Scan, or play with the monitor on. For HiganRTool netplay replays, register your names, then press "Reload" |
| Match stats do not appear | Scan, or play with the monitor on (only HiganRTool replays appear just by importing them) |
| A saved replay is not in the list | Press "Reload". If it still does not appear, check "Target folders" in the scan window and "Replays excluded from registration" in "Settings" |
| The value trend is empty | Scan that replay |
| The hit windows are empty | If "Capture hit windows" on the "Hit windows" tab of "Settings" is off, turn it on and run "Rescan". Replays with no hits have none |
| "This hit window can't be shown because its record is incomplete." | Run "Rescan" on that replay |
| "Not recording: the tick hook could not be set up. See the log for the reason." | See that day's log in `data\logs\`. If `th09_inject.exe` or `th09_tickhook.dll` is missing, extract the distribution zip again (if your antivirus software quarantined it, add this tool's folder to the exclusions) |
| "Not recording: a different version of the DLL is loaded in the game. Close the game and start it again." | Close PoFV and start it again (this can appear after you update this tool) |
| "Not recording: the game is running as administrator. Start the game again without administrator rights." | Close PoFV and start it again, not as administrator |

### Current limitations

- Only ver.1.50a is supported.
- Records made by monitoring HiganRTool netplay have not been fully verified with the actual game. Please tell us if you find strange records.
- Scans have been verified only in windowed mode, not in fullscreen.
- Even on the English screen, the logs, some messages, and the names of characters, stages, music and spell cards are in Japanese.


## How it works

### Files loaded into the game

For scans and monitoring, `th09_inject.exe` loads `th09_tickhook.dll` into the game to read the data of every frame.
Because this works on the memory of another program, your antivirus software may show a warning.

- These two files are in `native` inside the `Enmacho` folder. If you move or delete them, neither scanning nor monitoring works.
- The loaded DLL stays until you exit the game.
- Only during a scan, this DLL takes over the wait between frames, the screen output and the sound. It changes only the game's memory and puts it back when the scan ends.
  Even if this tool crashes during a scan, the game returns to its usual speed in about 30 seconds.

### How game files are handled

The PoFV exe, settings and save data are not rewritten.
The only thing written is replay slot 25 (`th9_25.rpy`), which scans use.

- If slot 25 holds a replay, it is renamed to `th9_25.rpy.tickscan.bak` during the scan and put back when the scan ends.
- If this tool crashes during a scan, it is put back the next time you start the tool or a scan.
- If slot 25 then holds a different replay that you saved yourself, that replay is not deleted but kept as `th9_25_kept.rpy`.

### Internet access

The tool connects to the internet only to check for updates at startup and to download them.
Your records and settings are not sent.
Update files are verified with the developer's signature and a hash (SHA-256), and files that do not match are not used.


## Changelog

The changes in each version are in [CHANGELOG.en.md](CHANGELOG.en.md).


## About the use of AI

The code of this tool was written by AI (Claude).
It is open source to make how it records and analyzes public.

I decide what to build, what to record, and how to show it (such as what is recorded, how the stats are counted, and how the screens look).
I also make the decisions that come up during implementation, such as how it behaves, the on-screen wording, and the controls.
In addition, when testing with the actual game, I run the monitor and scans on my own plays and replays, and check the records and screens to decide what needs to be fixed.

For the memory locations of the game and the replay format, I referred to earlier analyses by others.
For replay decoding, I learned the method from py-tsadecode by 32th-System and wrote the implementation for this tool.

I have a basic knowledge of computers, but I am still learning how to read the game's memory, the replay format, and how to design the record database, through earlier materials and web searches, so there may be places where my understanding or the implementation falls short.
It comes with no warranty, as stated in the license, but I take responsibility for this tool and intend to keep maintaining it as far as I can.
Thank you for your understanding.

<!-- zip:skip -->
## For developers

### Building

#### The recording and analysis app (C#)

You need the .NET SDK (the version written in `csharp/global.json`).

```
dotnet publish -c Release -r win-x64 csharp/TH09.Drive/TH09.Drive.csproj
dotnet publish -c Release -r win-x64 csharp/TH09.Update/TH09.Update.csproj
dotnet publish -c Release -r win-x64 csharp/TH09.Shell/TH09.Shell.csproj
```

Collect the exe and DLL files produced in each project's `bin/Release/<version>/win-x64/publish/` into the same folder.

| exe | Role |
|---|---|
| `EnmaCho.exe` | The app itself |
| `EnmaCho_drive.exe` | The child process that scans, monitors and imports |
| `EnmaCho_update.exe` | The program that replaces the files during an update |

#### The two files loaded into the game (C, 32-bit)

`th09.exe` is 32-bit (PE32/i686), so the injected DLL and the injector must also be built as 32-bit.
`-m32` cannot be used with the 64-bit MinGW, so you need a separate i686 toolchain.

1. Get `w64devkit-x86-<version>.7z.exe` (a self-extracting 7z) from https://github.com/skeeto/w64devkit/releases .
2. Extract it to `C:\toolkit\_x86tmp` (extracting directly into `C:\toolkit` overwrites an existing 64-bit version).
3. Move `C:\toolkit\_x86tmp\w64devkit` to `C:\toolkit\w64devkit-i686`.
4. If you put it somewhere else, set the environment variable `TH09_I686_BIN` to its `bin` folder.

Then run these two:

```
native\th09_tickhook\build.bat
native\th09_inject\build.bat
```

Put the resulting `th09_tickhook.dll` and `th09_inject.exe` in `native\th09_tickhook\build\` and `native\th09_inject\build\` under the folder that contains `EnmaCho.exe`.

### Tests

- This repository runs tests with GitHub Actions on every push and pull request (building the C# projects with the self-tests of each component, and building the two files loaded into the game).
- Some tests, such as checks that use the actual game, run only in the development environment (the data they read is not in this repository).
- Dependency updates (NuGet packages, the .NET SDK and GitHub Actions) are checked weekly with Dependabot and taken in only after the tests pass.
<!-- /zip:skip -->


## License

GPL-3.0 ([LICENSE](./LICENSE)).
The licenses of the bundled third-party libraries are listed in [THIRD-PARTY-NOTICES.md](./THIRD-PARTY-NOTICES.md).


## Developer and distribution

Mako-th

<https://github.com/Mako-th/Enmacho>
