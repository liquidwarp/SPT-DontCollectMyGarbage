⚠️ **Don't use this unless you have _ample_ RAM to spare and are comfortable risking a crash for slightly smoother raids.** ⚠️

Please read the rest of the description before installing.

## What

Client mod that disables Unity's garbage collection (GC) during raids, unconditionally.

## Why

EFT can disable Unity's GC during raids if your system meets a minimum RAM requirement. SPT 5.0 raises that threshold to keep GC enabled throughout the raid.

**It's a good thing. You _most likely_ want the game to collect garbage during your raid.**

_But_, if you have enough RAM to make it through the whole raid, you might be able to spare yourself a few of those 50 ms frames.

## How

Before each raid, the mod lowers the RAM threshold to 0 GB on your client. EFT then disables Unity's GC for the raid and re-enables it afterwards.

With SPT 5.0's switch to IL2CPP, client mods run in a separate .NET runtime. Its garbage collector remains active throughout the raid.

## Why NOT

Guess what happens if you run out of memory and the game can't GC? Yeah, bye raid.

How much RAM you'll need depends on the map, how long you stay in raid and what mods you're running.

## Installation

You probably shouldn't be using this if you don't know how to install it.

FIKA: only install on player, graphical clients. Not on the headless where GC hitches don't really matter anyway.
