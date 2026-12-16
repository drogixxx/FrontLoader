FrontLoader: mods for Ground in Flames
======================================

GETTING STARTED
1. Unpack the whole archive into any folder (do not run it from inside the archive).
2. Run FrontLoader.exe. It finds the game by itself, the game must be installed in Steam.
3. Tick the mods you want and press "Play with mods".

The launcher is in English. For Russian, press the "Русский" button at the top right.

A line "Mods: ..." appears in the top left corner of the main menu.
Click it to see the list of mods and any errors.

If Windows says "Windows protected your PC", that is because the program has no paid signature.
Press "More info", then "Run anyway".

INSTALLING A MOD
Drop the mod's .zip onto the launcher window. You can also do it by hand: unpack the mod's folder into "mods".

If two mods change the same thing, the one higher in the list wins.
To change the order, hold a mod with the left mouse button and drag it.

The archive already has two examples, they are switched off. Turn them on to check that everything works.

LOCAL GAME
Instead of "Multiplayer" the menu has "Local game". The computers connect directly, without servers.
1. You need a shared network: your home network or Radmin VPN (everyone joins the same Radmin network).
2. One player presses "Create a room". The room's address appears at the top, click it to copy.
   If Windows asks about network access, allow it, otherwise friends cannot connect.
3. The others type in that address and press "Connect".

The mods, their order, the game version and the loader version must be the same. If something differs, you cannot join,
and the game tells you what exactly. The easiest way is to send your friend your "mods" folder and the "mods.json" file.
This check protects from mistakes, not from cheaters: play with people you know.

* If the room's host leaves, the battle ends. If there were two of you, the other player can finish it alone.
* If the battle goes out of sync (the game reports a desync), the cause is a mod that calculates differently for each player.
* Without Radmin VPN, port 24777 (TCP and UDP) must be opened on the host's router.

GOOD TO KNOW
* The modded game does not contact any servers: not the game's server, not Epic, not Steam, not Discord.
  It has no public rooms. To play with strangers, start the normal game through Steam, without mods.
  The loader does not affect the normal game.
* The modded game has separate saves. Your normal saves do not change.
* Steam achievements do not count with mods.
* Factions that the game unlocks only after signing in to the server are not available with mods.
* Mods with a .dll are programs. Only install them from people you trust.
* After a game update the loader may say that it does not fit the new version. Then you need a newer loader.

SOMETHING DOES NOT WORK
Press "Open log". Lines with "ERR" and "STOP" tell you which mod is broken and why.
You can send the log.txt file to the mod's author.

HOW TO UNINSTALL
Delete the loader's folder and the "GroundInFlames_Modded" folder next to the game (in steamapps\common).
Windows shows that folder as more than 2 GB, but while the game is installed these are the same game files,
and they do not take up the space twice. If you uninstall the game, delete this folder too, or the space is not freed.
Saves of the modded game: %APPDATA%\Godot\app_userdata\GroundInFlames_Modded

Unofficial program, not affiliated with the game's developer.
