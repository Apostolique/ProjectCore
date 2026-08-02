# Entry for the MonoGameJam on itch.io
![Alt text](keyboard-layout.png?raw=true "keyboard-layout")

## Builds

* [ProjectCore](https://apos.itch.io/projectcore) on itch.

## Platforms

`Game/` holds all the code. Each folder under `Platforms/` is a host that links it in.

| Platform | Framework | Notes |
| --- | --- | --- |
| `DesktopGL` | MonoGame | Windows, macOS, Linux. This is the one the release workflow ships. |
| `WindowsDX` | MonoGame | Windows only. |
| `BlazorGL.KNI` | KNI | Runs in the browser, and it's what goes to itch.io as an HTML5 build. |

## Run

```
dotnet run --project Platforms/DesktopGL
dotnet run --project Platforms/WindowsDX
```

The browser build serves itself:

```
dotnet run --project Platforms/BlazorGL.KNI
```

## Publish

```
dotnet publish Platforms/DesktopGL -c Release -r win-x64 --self-contained --output artifacts/windows
dotnet publish Platforms/DesktopGL -c Release -r linux-x64 --self-contained --output artifacts/linux
```

macOS ships as an `.app` bundle instead, built by a script that has to run on a Mac:

```
./Platforms/DesktopGL/package-osx.sh 2.0.0 artifacts/osx
```

The bundle carries a full tree per architecture and a shell launcher that picks between
them, because a self-contained .NET app ships framework assemblies compiled per
architecture and `lipo` can't merge those. Every Mach-O in it gets ad-hoc signed, which is
the part that can't happen anywhere but macOS: Apple Silicon kills any process whose images
aren't signed, so an unsigned build is one that never starts. The publish also turns
NetCoreBeauty off for `osx-*`, since it patches `hostfxr` and a patched Mach-O is invalid.

The web build lands in `artifacts/web/wwwroot`, with the `index.html` at its root. That
folder is what goes to itch.io:

```
dotnet publish Platforms/BlazorGL.KNI -c Release --output artifacts/web
```

Pushing a `v*` tag builds all four and sends them to itch.io on the `windows`, `osx`,
`linux`, and `html5` channels. Running the workflow by hand from the Actions tab builds
everything and publishes nothing, which is the way to check a change to it without minting
a tag.

## Icons

The macOS bundle needs an `.icns` and nothing else in the repo produces one:

```
python Tools/make-icns.py
```

## Controls
The numbers on the keys stand for tower numbers. 1,2,3 are used upon selecting a tower with left mouse button. Hover over a tower to see it's range. Right click to place a new tower.

## Description:
Tower defense game where the paths constantly change and you have to move your towers around to stay alive. Do your best in order to ensure that you survive as long as possible! (TIP: Moving around a tower resets it's attack cooldown to only half! So keep moving!)

## Creators:
This game was created by Lightning2x and Apos. Follow us on Twitter:

[@Lightning2KHD](https://twitter.com/Lightning2KHD)

[@JeanDavidMoisan](https://twitter.com/JeanDavidMoisan)

## Game Showcase

[![Gameplay thumbnail](https://img.youtube.com/vi/QqVwQMF2OHc/maxresdefault.jpg)](https://www.youtube.com/watch?v=QqVwQMF2OHc)

https://www.youtube.com/watch?v=QqVwQMF2OHc
