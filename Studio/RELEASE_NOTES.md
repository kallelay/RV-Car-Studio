RV Car Studio 3 is a new car editor for Re-Volt / RVGL, written again from the start: you work on the car directly in the 3D view.

## Download

- **Windows, installer: `RvCarStudio-3.0.6-win-x64-setup.exe`**. For your user only, no admin rights needed.
- **Windows, zip: `RvCarStudio-3.0.6-win-x64.zip`**. Unzip it anywhere and run `RvCarStudio.exe`. Nothing to install.
- **Linux (64-bit): `RvCarStudio-3.0.6-linux-x64.tar.gz`**. `tar -xzf` it and run `./RvCarStudio`. Tested on Ubuntu 24.04.
- `RvCarStudio-3.0.6-source.zip`: the source they were built from. `SHA256SUMS.txt`: checksums.

## New in 3.0.6

- **Fixed: changes could be lost.** After changing a value, opening the Files tab took away the "not saved" mark, and closing then dropped the change without asking. The same went for text typed in parameters.txt. The mark now goes only after a save that worked. If you have an older version, please update.
- **Undo and saving:** a change undone after a save is saved as you see it, for models and hulls too. Undo takes Auto shade back in one step, and "Back to the shading it had" leaves the other changes alone. Typing in parameters.txt no longer drops unsaved work on the models, and undo takes the typed text back. Ctrl+Z in a text box shows the old value there too.
- **Renaming a car** keeps everything: the car is saved, moved and opened again from its new folder. It says when other cars use its files. Only changing big and small letters works too.
- **parameters.txt:** values taken off (carbox, sounds, own cameras, AI) stay off after a save. Names with quotes, braces or letters the game can't read no longer break the file. Numbers like 1,5 are read as the game reads them.
- **The race no longer stands still:** Drive here during a race ends the race first. When the graphics driver starts over (the PC woken from sleep, a driver update), the 3D view starts again by itself, and says so if it gets no picture.
- **Packs:** when the packlist leaves the game's root folder out, new and installed cars go into packs\local, where the game finds them, and Car Studio says when "local" is missing from the list.
- One car that can't be read no longer empties the whole car list. A copy of a car takes the typed text along. A zip no longer packs the older zip in the car's folder. Tool settings (what to generate, laps, hull follows the body) are no longer undo steps.
- A save that fails says so and keeps your changes. Models, hulls, textures and zips are written whole before they replace the old file. A file another program holds for a moment (Dropbox, a virus scanner) is tried again for a second. Revert asks first.
- UV editor: 1, 2 and 3 pick points, edges or faces. Points and edges move, size, turn, snap and flip on their own; Weld joins points, Split parts them. F shows what's picked, W hides the lines.
- Race here: a new course, the School playground, long and blank, over hills and changing ground. It takes the place of the built-in roads.
- Pictures in the car list show the outside of the car, racing stripes run along the car's middle, and wheels keep an even shade as they turn.
- New car refuses a body or wheel in the wrong scale, and the car check says it too.
- Textures saved by editors that swap files are seen.
- Thanks to Burner94, CityWalker, Halogaland, MythicMonkey, Nero and Skarma, now named in About.

## New in 3.0.5

- Shade tab: paint the corner colours by hand, on the car in the 3D view: darken, lighten, tint, colour and soften. Auto shade first, then touch it up.
- The same for see-through (vertex alpha): clearer, more solid, soften. The polygons' translucent mark is set and taken away by itself.
- An exact colour or see-through, or a fade from top to bottom, front to back or left to right: on a whole part, or on picked vertices.
- The view can show only the corner colours, or only the see-through.
- Windows: an installer too, for your user only.
- The mod manager (rvmm) is found by itself: its folder in your user folder, also when the user folders are on another drive (D:\Users\...), then RVGL's usual folders. File > Game folder offers it whenever it isn't the folder in use, and a kept folder that looks wrong leads to it at the start.

## New in 3.0.4

- The game folder: today RVGL is often spread over folders (rvgl.exe in one, the cars in others, the mod manager's folder above them). Pick any of them and Car Studio finds the folder RVGL starts from, reads every pack in its packlist, and finds rvgl.exe in its pack.
- A wrong folder is said to be wrong: a folder without cars isn't taken, and one without rvgl.exe or without any of the game's own cars (a mod folder like packs\local) is only taken after asking. A folder kept from last time that looks wrong is pointed out at the start.
- The first time, an RVGL found on the PC (the mod manager's, RVGL's installer's, the usual folders) is offered before the folder picker.
- Test run with rvgl.exe in a pack: started with -basepath and -packlist, the way the mod manager starts it.

## New in 3.0.3

- Carbox maker: a new look, "Toyo", made the way Toyo's carbox was: the car's own colour behind it, the whole car from the front left, its name on top with a short line under it, a second line (the year) at the bottom. The stock look stays the default.
- Carbox maker: Text height now works whatever the length setting, and Line spacing sets the room between lines (the name and its second line, the echoes). A second line of text, with its own height and colour.

## New in 3.0.2

- A game with many cars: the first car opens at once. Before, the window could stand still for minutes while the pictures of the whole list were made. Now only the rows you see get theirs, as you scroll.
- Big textures: a car with a 2048 texture opens faster.

## New in 3.0.1

- A Linux version. File names with the game's backslashes are read right there, so installing cars and exporting .obj work too.
- Full documentation with pictures, in the download: Help > Documentation.

It asks for your RVGL folder the first time (any folder of it will do, also the mod manager's). Your own folder's `cars` are used; the game's own files are never overwritten: changes to a stock car go to `packs\local`.

## What's in it

- **Pro and Easy.** Pro shows everything, RVGL's own values too. Easy has the layout of the old RV Car Studio: Edit Menu, Render Settings, tips.
- **Editing in the 3D view**: move, turn and size parts with handles; edit the vertices of models and of the collision hull; with undo.
- **New car**: a repaint, a remodel, or your own body, wheel and texture (`.prm` or `.obj`). Tours walk you through each.
- **Paint**: hue, colour swaps and skins seen live on the car, and a UV and texture editor.
- **Shading**: light and contact shadows baked into the model, its normals, its shadow.
- **Collision hull**: spheres fitted to the body's outline, convex parts, all editable.
- **Carbox maker**: the car cut out of the view, the stock look, the name in any direction, kerning and size.
- **Handling**: how it drives, worked out as you edit; take the handling of another car; drive or race it right there, or in RVGL with one key.
- **Package**: a check of the car, its readme and a zip ready to share.
- Cars from a zip or folder installed safely, with undo.

## Good to know

- It isn't signed, so Windows may ask before it runs the first time.
- On Linux, Test run starts RVGL but you pick the car and the track yourself, and gamepads don't work in Drive here. The carbox name uses another heavy font when Impact isn't installed.
- macOS: it builds from source, but hasn't been tested on a Mac.
- The hull's fit is a good start, not a replacement for a test race: Test run (F5) is the final check.

GPL v3. Re-Volt is the property of its owners; RVGL is the work of the RVGL team. No game data is included.
