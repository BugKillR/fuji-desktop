# Fuji Desktop

[Türkçe](README.tr.md)

An unofficial Windows app for Fujifilm X and GFX cameras. See what is on the camera, look at photos and videos in
full size, check the film simulation recipe of every shot, and import the ones you want, by USB cable or wirelessly.

![The shots on a camera, sorted by day, with the film simulation recipe of the chosen one](docs/shots.png)

Fuji Desktop is not made, approved or supported by Fujifilm.

## What it does

- Shows the shots on the camera by day, with their size, format and film simulation
- Opens photos and videos large, with zoom, and swiping from one to the next
- Shows the full recipe of a photo: film simulation, dynamic range, grain, white balance, tone curve and more
- Imports JPEG, RAF, HEIF and MOV files into one folder per day, and remembers what you already have
- Plays imported videos right in the app
- Works by USB cable, over the camera's own Wi-Fi, and with a folder or SD card

## Install

You need a 64-bit PC with Windows 11. Windows 10 (version 2004 or later) should work too, but hasn't been tried.

1. Download **[FujiDesktopSetup.exe](../../releases/latest/download/FujiDesktopSetup.exe)**, about 69 MB.
2. Open it and choose **Install**. It doesn't need an administrator, and everything the app runs on is included.
3. Open **Fuji Desktop** from the desktop or the Start menu.

![The setup, with one button to install](docs/setup.png)

The setup isn't signed, so Windows may show "Windows protected your PC" the first time. If you downloaded it from this
page, choose **More info**, then **Run anyway**. You can also [build it yourself](#build-it-yourself).

To play videos from newer cameras, Windows also needs Microsoft's *HEVC Video Extensions* from the Microsoft Store.

**To update,** open the setup of a [newer version](../../releases/latest). Your settings and import history stay.

**To remove the app,** open Windows' **Settings > Apps > Installed apps**. Your photos and videos stay.

### Without installing

**FujiDesktop.exe** in the [latest release](../../releases/latest) is the app alone, in one file of 26 MB that you can put anywhere. It
needs the .NET 11 Desktop Runtime (x64) from [Microsoft's site](https://dotnet.microsoft.com/download/dotnet/11.0) or from this command:

```powershell
winget install Microsoft.DotNet.DesktopRuntime.11
```

To remove it, delete the exe and the folder `%LOCALAPPDATA%\FujiDesktop`.

## Connect by cable

This is the fast way, and the only one for RAW files.

1. On the camera, set **Network/USB setting > Connection mode** to **USB card reader**.
2. Connect the USB cable and turn the camera on.
3. Open Fuji Desktop. Your shots appear by themselves.

## Connect without a cable

1. Turn on Bluetooth and Wi-Fi on the PC, unplug the USB cable, and close XApp on your phone.
2. In the app, choose **Connect wirelessly**.
3. The first time, hold down the camera's Bluetooth button, choose **Pairing**, and compare the code on both screens.
4. If the camera asks, press **MENU/OK** on it.

Good to know:

- Wi-Fi is much slower than the cable: about 6 seconds for a 4 MB photo on an X-E5, against a fraction of a second.
- Cameras don't offer RAW files over Wi-Fi, and files over 4 GB need the cable too.
- While connected, the PC is on the camera's Wi-Fi, so the internet may be out of reach. Your own Wi-Fi comes back afterwards.
- If XApp can't find the camera later, choose your phone on the camera under **Select pairing destination**.

## Look, choose, import

![A photo in the large view](docs/preview.png)

- **Look:** double-click a shot to open it large. Double-click the photo to zoom in on that spot and again to zoom out.
  Drag to look around, or to slide to the next shot when you aren't zoomed in.
- **Close:** use the ✕, press Esc, or click the black area beside the photo.
- **Choose:** tick shots one by one, or use **Select day**, **Unselect day** and **Select all not imported**.
- **Import:** press **Import**. The queue and progress are at the bottom left.

![Importing, with the queue at the bottom left](docs/importing.png)

Files go to `Pictures\Fuji Desktop`, or to a folder you choose with **Change**. Existing files are never overwritten.

### Keys and mouse

| Key | Action |
| --- | --- |
| Arrow keys | Move between shots |
| Space | Select or unselect, or play a video in the large view |
| Enter | Open or close the large view |
| Double click | Open the large view, then zoom in and out |
| Esc, Alt+Left, or the mouse's back button | Close the large view |
| Drag, or swipe with two fingers | Next or previous shot in the large view |
| Ctrl+A | Select everything shown |
| Ctrl+click, Shift+click | Select one more, or a range |
| Middle click, then move the mouse | Scroll, faster the further you move. Any click ends it |

## If something doesn't work

| What you see | What to do |
| --- | --- |
| The camera is connected, but shows no photos | Set the connection mode to USB card reader, then choose **Try again** |
| The camera isn't found at all | Turn it off and on, try another USB cable, as some only charge |
| "Import this video to watch it" | Videos play once they are on the PC. Until then you see their first picture |
| "Windows can't play this video here" | Install *HEVC Video Extensions* from the Microsoft Store |
| Pairing fails | Remove the camera in Windows' Bluetooth settings and the PC on the camera, then pair again |

The app keeps a log in `%LOCALAPPDATA%\FujiDesktop\log.txt`. If you attach it to an issue, read through it first.

## Tested cameras

Only an X-E5 with firmware 1.12 so far. By cable, photos, RAW files and videos all work on it. Wirelessly, pairing, listing
and importing JPEGs work, and importing a video hasn't been tried. Other X and GFX cameras may work. If you
try one, please open an issue and tell how it went.

## Privacy and your camera

- The app has no account, no ads and no tracking, and it doesn't use the internet. Everything stays on your PC.
- By cable, it opens the camera with read-only access.
- Wirelessly, it has to send the camera a few things before it shares photos: an entry in its pairing list named
  "Fuji Desktop", a request to start its Wi-Fi, and settings that only concern that connection.
- It has no functions for deleting photos, sending files to the camera, changing shooting settings or updating firmware.
- The camera's Wi-Fi password isn't saved.

## Build it yourself

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet publish src/App/FujiDesktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o dist
```

The app is then in `dist\FujiDesktop.exe`. To make the setup, which takes a minute or two:

```powershell
dotnet msbuild src/Setup/Package.proj
```

The setup is then in `dist\FujiDesktopSetup.exe`.

To run the tests, name a group and an empty folder for their pictures:

```powershell
dotnet run --project tests -- unit out
```

The groups are `unit`, `ui`, `large-ui`, `wireless`, `wireless-ui` and `setup`. They need no camera. There is also `radios`, which briefly
uses the PC's own Bluetooth and Wi-Fi.

| Folder | What is in it |
| --- | --- |
| `src/Core` | Talking to cameras, reading photo details, importing |
| `src/App` | The window |
| `src/Setup` | Installing, updating and removing |
| `tests` | The tests, with a make-believe camera |

## Credits

The typeface is [Geist](https://github.com/vercel/geist-font) and the icons are from [Lucide](https://lucide.dev). Their
licenses are in [THIRD-PARTY.txt](THIRD-PARTY.txt). The setup brings .NET along, with its licenses beside it. The landscapes
in the pictures above are drawn by the tests.

Fujifilm doesn't publish how the wireless connection works. This app builds on what these projects found out, all under
the MIT license: [fujikit](https://github.com/maam00/fujikit), [libfuji](https://github.com/petabyt/libfuji) and
[fuji-bridge](https://github.com/Th0rgal/fuji-bridge).

## License

[MIT](LICENSE). FUJIFILM and the names of its cameras and film simulations are trademarks of FUJIFILM Corporation, and are
used here only to say what the app works with.
