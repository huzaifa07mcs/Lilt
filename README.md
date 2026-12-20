# Lilt · Spotify lyrics for Windows

Lilt shows album art and synchronized lyrics in a floating glass widget. Click a timed line to jump to it in Spotify. Switch to a compact player or a lyrics-only view, and read Hindi lyrics in Roman Urdu.

## Download and run

1. Open **Releases** on this repository and download **Lilt-Windows.zip** from the latest release.
2. Extract the ZIP to a folder you want to keep and double-click **Lilt.exe**.
3. Play a track in the Spotify desktop app. If the widget is hidden, double-click its icon in the Windows notification area.

Lilt targets Windows 10 version 1809 or later and Windows 11. It uses the Windows media session, .NET Framework and WPF. You can run the extracted executable directly without a Spotify developer account or a paid API key. The executable is unsigned.

## Use the widget

Lilt follows the Spotify desktop session and hides when the session closes. Choose **Playback preview** from the tray menu to try it without playing music.

- The rounded glass card starts at 340 × 420 with a 40% dark tint. Drag the header or blank space to move it and drag the edges to resize. **Lock Widget Position** fixes its geometry. Controls stay visible by default. Enable **Auto-hide controls** to fade them when the pointer leaves. Reopening Lilt turns off click-through.
- Click a timed lyric to play from that line. The card shows the previous, current and next lines. Use arrow keys on a focused line to browse. Untimed words scroll according to playback progress; they have no individual seek points. The mouse wheel adjusts Spotify’s local Windows mixer session.
- Click the red × to quit or the amber circle to enter the 68-pixel mini-player. Click the amber button over the artwork to expand it again. Enable **Auto-Compact When No Lyrics** to switch to the mini-player when lookup finishes without lyrics. Otherwise the empty area is blank and the card becomes shorter.
- Use the playback buttons to go back, pause or resume, and skip. Click or drag the progress bar to seek. With the bar focused, the arrow keys seek five seconds.
- Use **…**, right-click the widget, or right-click the tray icon for options. The menu includes **View**, **Background opacity**, **Always on top**, **Click through**, and **Start with Windows**.
- **Lyrics only** hides the header and transport. Right-click the lyrics to change views. The tray menu remains accessible in click-through mode.
- **Minimize to tray** or Escape hides the widget. **Quit Lilt** exits it. **Playback preview** displays two original silent timing examples without controlling Spotify.
- **Hindi lyrics in Roman Urdu** is enabled by default. Lilt transliterates Devanagari locally and keeps the source timestamps. Turn this off in the **…** menu to see the original script.
- At 0% the background is clear. At intermediate settings Windows 11 clips native blur to the rounded card. Windows 10 and systems where the backdrop is unavailable use transparent tint alone. At 100% the album-tinted background is opaque.

## Lyrics and privacy

Online lookup sends the song title and artist to the providers below. LRCLIB can also receive the album and duration. Hindi transliteration runs locally. You can turn online lookup off in the **…** menu and use your own LRC files.

Lilt checks your lyric library when Spotify changes tracks. For online searches it cleans soundtrack, official-audio, feature and remaster tags, then tries LRCLIB exact lookup and fuzzy search with duration matching. Unison supplies secondary synced lyrics. If only plain lyrics are available Lilt displays those, querying Lyrics.ovh when the earlier sources have no words. Online lookup is enabled by default. Switch off **… → Fetch synced lyrics online** for local-only playback.

LRCLIB offers a free, keyless public API with community-contributed lyrics. Coverage varies by recording. Lilt checks track identity and timing, keeps recent results in memory, and retries temporary network failures. A new track cancels the previous request. [LRCLIB API documentation](https://lrclib.net/docs)

Unison allows personal projects to read its community catalog without a key. Lilt verifies the recording using the available artist, title, duration and album metadata, reads line or word timestamps, and shows links to the song and its contributor below the lyrics. [Unison API and attribution terms](https://github.com/better-lyrics/unison#attribution)

To supply your own lyrics, choose **… → Import LRC…** and select a timestamped file you created or have permission to use. Lilt associates the file with the displayed artist and title and reuses it offline.

Alternatively, choose **Open lyrics folder** and place a file named `Artist - Title.lrc` there. Replace Windows-invalid filename characters with underscores. Imported files take precedence. Lilt detects edits to the library automatically.

Use UTF-8, or UTF-16 with a byte-order mark. Timestamps, repeated timestamps, millisecond offsets, and simultaneous translations are supported. Example with original text:

```text
[00:00.00]The sky unfolds
[00:03.00]Light settles on the sill
[00:06.00]بارش تھم گئی
[00:09.00]खिड़की पर धूप है
[00:12.00]ਵਿਹੜੇ ਵਿੱਚ ਚਾਨਣ ਹੈ
```

Timing follows the position Spotify publishes to Windows. Playback controls reflect the capabilities Spotify exposes for the current item.

## Build and run

From a 64-bit Windows PowerShell prompt in the project folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\dist\Lilt.exe
```

The build uses the installed .NET Framework C# compiler, WPF assemblies, and Windows WinMD metadata. The icon and UI are embedded in the executable. No package restore is required. To install the per-user executable and create the desktop shortcut:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Launch
```

Run `powershell -ExecutionPolicy Bypass -File .\build.ps1 -Package` to create `dist\Lilt-Windows.zip` with the executable and license.

Settings and imported lyrics live under `%LOCALAPPDATA%\Lilt Widget`. The optional install script also puts the executable there. Enabling **Start with Windows** adds the named value `Lilt Widget` under the current user's Windows Run key. To uninstall, disable startup, quit Lilt, and remove its shortcut and application files. Keep the Lyrics subfolder if you want to retain imported files.

## Verification

Build the test programs with `build.ps1 -Tests`. Run `dist\Lilt.Tests.exe` in an unlocked interactive Windows desktop session. It creates temporary test windows, measures actual desktop blur, exercises the tray and controls, and publishes a temporary Windows media session to test transport and lyric events. It writes a cropped widget image to `verification-output\widget.png`.

With Spotify open, `dist\Lilt.LiveTest.exe` reports its published session. Adding `--exercise` briefly pauses, seeks, and resumes the current song, uses a temporary timing file if needed, and requests restoration of the original position and play state. Run this interactive check when you intend to interrupt playback.

Run `dist\Lilt.LiveTest.exe --fallback` to test the two live catalogs for “Toot Gaya” and verify a positive Unison result on a reference recording. This test uses track metadata and leaves playback running.

## License

Lilt is an independent project distributed under the [MIT License](LICENSE). Music, album artwork, and lyrics belong to their respective rights holders. Spotify and the lyric providers are independent services with their own terms.
