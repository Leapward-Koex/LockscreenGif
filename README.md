<p align="center">
  <img src="LockScreenGif/Assets/WindowIcon.png" width="96" height="96" alt="">
</p>
<h1 align="center">Lockscreen Gif</h1>
<p align="center">Use a GIF or video file to animate your Windows lock screen.</p>
<p align="center">
  <strong><a href="https://github.com/Leapward-Koex/LockscreenGif/releases/latest">Download for Windows</a></strong>
  · <a href="#set-your-first-animation">Quick start</a>
  · <a href="FAQ.md">FAQ</a>
</p>

## Demos

<table align="left">
  <tr><th width="720">Video file input demo</th></tr>
  <tr>
    <td width="720">
      <video controls width="100%" src="https://github.com/user-attachments/assets/c0a92d7f-977e-4e26-9f02-4ba1aab49b82"></video>
    </td>
  </tr>
</table>
<table align="left">
  <tr><th width="720">GIF file input demo</th></tr>
  <tr>
    <td width="720">
      <video controls width="100%" src="https://github.com/user-attachments/assets/f88d6dac-55b6-412e-8341-e46a92b6b9a1"></video>
    </td>
  </tr>
</table>
<br clear="all">

## Install

You’ll need **Windows 11 24H2 or later (x64)**.
Open the [latest release](https://github.com/Leapward-Koex/LockscreenGif/releases/latest)
and run the x64 **MSI** under **Assets**. If you prefer the ZIP, extract it and
open `LockscreenGif.exe`.

## Set your first animation

1. In Windows, open **Settings → Personalization → Lock screen** and select
   **Picture**. Open Lockscreen Gif and follow any steps in **Prerequisites**.
2. Choose a file.
   - **Choose GIF** opens your animation directly in the preview.
   - **Choose video** opens an MP4 or MKV in the editor. Trim the clip, adjust the
     resolution or frame rate under **Output settings** if needed, then select
     **Continue** to preview the GIF. Use **Save GIF…** if you want a copy to use later.
3. In the preview, select **Set lock screen** to apply the animation.
4. When the app asks **“GIF applied. Lock your screen now?”**, choose **Lock now**
   to see the animation on your lock screen.

## Help and privacy

On first launch, Lockscreen Gif picks a supported language from your Windows
preferences. Choose any of the 22 languages under **Settings → Language**.
The interface updates immediately, and the choice is saved for the next launch.
All translations work offline.

See the [FAQ](FAQ.md) if the animation stays still, setup fails, or you want to
remove the animation.

Usage analytics are enabled on first launch. You can turn them off under
**Settings → Analytics**. [How analytics work](docs/analytics.md)

## Development

[Build and package](docs/build.md) · [Code style](docs/code-style.md) ·
[Video editing](docs/video-editing.md) · [Diagnostics and logs](docs/diagnostics.md) ·
[Localization spec](docs/localization.md)
