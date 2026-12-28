# Fuji Desktop

[Türkçe](README.tr.md)

An unofficial Windows app for Fujifilm X and GFX cameras. See what is on the camera, look at photos and videos in
full size, check the film simulation recipe of every shot, and import the ones you want, by USB cable or wirelessly.

**[Download Fuji Desktop for Windows](../../releases/latest/download/FujiDesktopSetup.exe)** and see [how to install it](#install).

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

You need a PC with Windows 11. Windows 10 should work too, but hasn't been tried.

1. **[Download the setup](../../releases/latest/download/FujiDesktopSetup.exe)**. It is one file named FujiDesktopSetup, about 69 MB.
2. Open it from your browser's list of downloads, or from your **Downloads** folder.
3. Choose **Install** and wait a few seconds. If you don't want a shortcut on your desktop, untick the box first.
   The recommended folder suits most people. To install somewhere else, on another drive for example, choose **Change** first.
4. Choose **Open Fuji Desktop**.

<img src="docs/setup.png" width="49%" alt="The first page of the setup, with the folder to install to, a box for a desktop shortcut and a button to install"> <img src="docs/setup-done.png" width="49%" alt="The last page, with a button to open the app">

That's all. There is nothing else to download or set up.

### If your PC warns you

Fuji Desktop is new and doesn't have a paid signature, so your browser or Windows may say that they don't know it. Go on only if
you downloaded it from this page.

| What you see | What to do |
| --- | --- |
| Edge says the file "isn't commonly downloaded" | Point at the file in the list of downloads and choose **…**, then **Keep**, **Show more** and **Keep anyway** |
| A blue window says "Windows protected your PC" | Choose **More info**, then **Run anyway** |
| The setup says "Windows doesn't allow installing in that folder" | Some folders, such as Program Files, belong to Windows. Choose another one, or **Reset** for the recommended one |
| Windows says that Smart App Control blocked the app | Windows makes no exceptions here, so the app can't be installed on this PC for now |

### Later

- **To update,** choose **Update** when the app says that a new version is here. It downloads it, closes for a moment and opens again by itself.
  After **Later**, a **New update** button stays at the bottom left until you want it. An import is never interrupted.
- **If you have version 0.4.10 or older,** the app doesn't know about updates yet, so do it by hand once: [download the setup](../../releases/latest/download/FujiDesktopSetup.exe) again and open it. It finds the app wherever you installed it. Your settings and import history stay.
- **To move the app to another folder,** open the setup, choose **Change**, pick the folder and choose **Move**.
- **To remove the app,** open Windows' **Settings > Apps > Installed apps** and find Fuji Desktop. Your photos and videos stay.
- **If a video doesn't play,** get *HEVC Video Extensions* from the Microsoft Store. Windows needs it for videos from newer cameras.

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

- **Look:** double-click a shot to open it large. Roll the mouse wheel to zoom in and out where the mouse points,
  or double-click the photo to zoom in on that spot and again to zoom out. Drag to look around, or to slide to the next shot when you aren't zoomed in.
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
| Mouse wheel | Zoom in and out in the large view |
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

- The app has no account, no ads and no tracking. Everything stays on your PC.
- It uses the internet only for updates: when it opens, and every five minutes while it is open, it asks GitHub for the newest version. It sends nothing about you
  or your photos. As with any website, GitHub sees your internet address.
- By cable, it opens the camera with read-only access.
- Wirelessly, it has to send the camera a few things before it shares photos: an entry in its pairing list named
  "Fuji Desktop", a request to start its Wi-Fi, and settings that only concern that connection.
- It has no functions for deleting photos, sending files to the camera, changing shooting settings or updating firmware.
- The camera's Wi-Fi password isn't saved.

## Build it yourself

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet run --project src/App
```

opens the app, and this makes the setup, which takes a minute or two:

```powershell
dotnet msbuild src/Setup/Package.proj
```

The setup is then in `dist\FujiDesktopSetup.exe`.

To run the tests, name a group and an empty folder for their pictures:

```powershell
dotnet run --project tests -- unit out
```

The groups are `unit`, `ui`, `large-ui`, `wireless`, `wireless-ui`, `update` and `setup`. They need no camera. There is also `radios`, which briefly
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
