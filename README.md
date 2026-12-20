<div align="center">
  <img src="assets/readme/lilt.png" width="72" height="72" alt="">
  <h1>Lilt</h1>
  <p><strong>Live Spotify lyrics on your Windows desktop</strong></p>
  <p>Follow the words as they play. Click a line to hear it again.</p>
  <a href="https://github.com/huzaifa07mcs/Lilt/releases/latest/download/Lilt-Windows.zip"><img src="assets/readme/download.svg" width="272" height="52" alt="Download Lilt for Windows (ZIP)"></a>
  <p>Windows 10 &amp; 11 &nbsp;·&nbsp; 73 KiB ZIP &nbsp;·&nbsp; <a href="https://github.com/huzaifa07mcs/Lilt/releases/latest">Release notes</a></p>
</div>

![Lilt in three views on a sunset desktop. The expanded player shows artwork, timed lyrics and playback controls. The lyrics-only view and compact player sit on the right.](assets/readme/lilt-views.png)

## Get started

1. **[Download Lilt-Windows.zip](https://github.com/huzaifa07mcs/Lilt/releases/latest/download/Lilt-Windows.zip)** and choose **Extract All** in File Explorer.
2. Open the extracted folder and double-click **Lilt.exe**. Keep it in a folder you plan to use long term.
3. Play a song in the **Spotify desktop app**. Lilt picks up the track, artwork, and playback position from Windows.

**Can’t see the widget?** Lilt hides when Spotify has no active media session. Double-click the Lilt icon in the Windows notification area to bring it back. Right-click the icon and choose **Playback preview** to try the silent examples shown above.

Lilt runs on Windows 10 version 1809 or later and Windows 11. The portable executable is unsigned. You can use it without a Spotify developer account or a paid API key.

## Choose a view

| View | What you see | How to open it |
| --- | --- | --- |
| **Expanded** | Album art, three lyric lines, a seek bar, and playback controls | Open Lilt or choose **… → View → Expanded** |
| **Compact** | Artwork, the current line or song title, and play/pause | Click the amber button. Click it again over the artwork to expand. |
| **Lyrics only** | The current lyric with the previous and next lines | Choose **… → View → Lyrics only** |

### Playback and shortcuts

- **Replay a line.** Click any timed lyric to start there, even when paused. Focus a line and use the arrow keys to browse.
- **Seek or adjust volume.** Drag the progress bar, or focus it and use the left and right arrows to move five seconds. Scroll over the widget to adjust Spotify’s volume in the Windows mixer.
- **Place the widget.** Drag the header or blank space to move it. Drag an edge to resize it. Open **…** to lock its position, keep it on top, or change the background opacity.
- **Hide or quit.** Press **Esc** to minimize to the tray. Click the red **×** to quit. Reopening Lilt restores mouse input after click-through.

## Read Hindi lyrics in Roman Urdu

Lilt converts Hindi written in Devanagari to Roman Urdu on your device. The pronunciation is approximate, and every line keeps its original timestamp. Turn off **… → Hindi lyrics in Roman Urdu** to see the original script.

![The same timed Hindi lyric in the original Devanagari script on the left and Roman Urdu on the right. Urdu and Punjabi lines keep their original scripts.](assets/readme/lilt-roman.png)

## Options and troubleshooting

<details>
<summary><strong>Lyrics are missing or scroll without timestamps</strong></summary>

Lilt checks local LRC files first. For online lookup it removes common release tags from track metadata, checks LRCLIB for an exact match, searches for a close duration match, then tries Unison. When only plain lyrics are available, Lilt scrolls them in proportion to playback. Those lines have no individual seek points.

Availability and timing vary by recording. If no words are available, the lyric area stays blank. Enable **Auto-Compact When No Lyrics** to switch to the mini-player instead.

To add your own timed lyrics, choose **… → Import LRC…** and select a file you created or have permission to use. Lilt associates it with the current song and reuses it offline. You can also choose **Open lyrics folder** and add a file named `Artist - Title.lrc`. Replace characters that Windows disallows in filenames with underscores.

Use UTF-8 or UTF-16 with a byte-order mark. Repeated timestamps, millisecond offsets, and simultaneous translations are supported.

```text
[00:00.00]The sky unfolds
[00:03.00]Light settles on the sill
[00:06.00]بارش تھم گئی
[00:09.00]खिड़की पर धूप है
[00:12.00]ਵਿਹੜੇ ਵਿੱਚ ਚਾਨਣ ਹੈ
```

</details>

<details>
<summary><strong>Appearance, startup, and removal</strong></summary>

Controls stay visible by default. Turn on **Auto-hide controls** to fade them when the pointer leaves. The background ranges from clear at 0% to opaque at 100%. On supported Windows 11 systems, intermediate settings use native blur. When Battery Saver disables the Windows backdrop, Lilt uses a local blur on supported 64-bit systems. Windows 10 and systems without the required effects use a translucent tint.

Enable **Start with Windows** from the tray menu to launch Lilt when you sign in. This adds a `Lilt Widget` entry to the current user’s Windows Run key.

To uninstall, disable startup, quit Lilt, and remove its executable and shortcut. Settings and imported lyrics live in `%LOCALAPPDATA%\Lilt Widget`. Keep the `Lyrics` subfolder if you want to save your imported files.

</details>

<details>
<summary><strong>Online services and privacy</strong></summary>

For Battery Saver blur, Lilt uses Windows Magnification to sample the area behind the visible widget four times per second. It reduces and blurs those pixels in memory. Lilt never saves or uploads them. Hiding the widget or setting opacity to 0% or 100% stops sampling.

Online lyrics are enabled by default. Lilt sends the track title and artist to the providers it queries. LRCLIB can also receive album and duration. Lilt caches recent results in memory. Turn off **… → Fetch synced lyrics online** for local-only lyrics.

- [LRCLIB](https://lrclib.net/docs) provides community-contributed timed and plain lyrics.
- [Unison](https://github.com/better-lyrics/unison#attribution) supplies additional matches. Lilt links to the song and its contributor when displaying a Unison result.
- [Lyrics.ovh](https://lyrics.ovh/) is a fallback for plain lyrics.

</details>

## For developers

Lilt uses C#, WPF, and Windows Global System Media Transport Controls. The build uses the .NET Framework compiler and Windows metadata already on a supported 64-bit Windows machine. The UI and icon are embedded in the executable.

<details>
<summary><strong>Build, install, and package</strong></summary>

From a 64-bit Windows PowerShell prompt in the project folder, run

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\dist\Lilt.exe
```

To install a per-user copy under `%LOCALAPPDATA%\Lilt Widget` and create a desktop shortcut, run

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -Launch
```

To create `dist\Lilt-Windows.zip` containing the executable and license, run

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Package
```

</details>

<details>
<summary><strong>Run the Windows verification suite</strong></summary>

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Tests
.\dist\Lilt.Tests.exe
```

Use an unlocked Windows desktop. The suite opens temporary test windows, measures the backdrop, exercises the tray and controls, and publishes a temporary media session to test transport and lyric events. It writes a cropped preview to `verification-output\widget.png`.

With Spotify open, `dist\Lilt.LiveTest.exe` reports its media session. The optional `--exercise` test briefly pauses, seeks, and resumes the current song. It uses a temporary timing file if needed and requests restoration of the original position and playback state.

Run `dist\Lilt.LiveTest.exe --fallback` to check live lyric catalogs for “Toot Gaya” and verify a positive Unison result on a reference recording.

</details>

## License

Lilt is an independent project released under the [MIT License](LICENSE). Music, artwork, and lyrics belong to their respective rights holders.
