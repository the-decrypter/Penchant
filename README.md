<img src="assets/penchant.png" width="72" align="left" alt="">

# Penchant

Use a drawing tablet as your mouse, without the shaky cursor and accidental drags.

[**Download for Windows**](https://github.com/the-decrypter/Penchant/releases/latest/download/Penchant-Setup.exe) &nbsp;·&nbsp; Windows 10 and 11, 2 MB, no driver, no admin rights

![The Penchant panel, the tablet setup and the circle menu](docs/images/overview.png)

## Why

Small tablets are lovely to hold and annoying to use for anything but drawing. The cursor jumps to wherever the
pen lands, a tap turns into a tiny drag, and the maker's driver wants to be its own application.

Penchant makes the pen move the cursor the way a laptop's touchpad does: slide, lift, land somewhere else, carry on. It keeps the
cursor still while you click, and smooths out shake when you're slow but not when you're fast. It's an icon next
to the clock and nothing else.

## What it does

- **Works like a touchpad.** Touch to move, lift and the cursor stays put. The pen's buttons click, drag and scroll, so moving around never clicks by accident. Prefer tapping? That's one switch. Prefer hovering, or a tablet that maps to the screen? Switch in a second, or automatically when an app such as osu! is in front.
- **Pen gestures** (experimental). Tap hard or hold to right-click, slide along an edge to zoom or scroll, press harder to grab. A short setup learns your own pressure first.
- **Game mode and a 3D aim trainer** (experimental). Aim with the pen at the sensitivity you already use, and let the shooting range find your best speed. Some competitive games ignore or don't allow input from tablet software, so check their rules.
- **Handwriting.** Write a word on the tablet in any text box and it's typed. The recogniser is the one in Windows, so nothing leaves your PC.
- **A keyboard for the pen.** Press pen button 2 twice to open it, then point and click the keys.
- **Reads to you.** Select text anywhere and hear it, with the words lighting up as they're spoken.
- **Setup that measures your hand.** A few minutes of sweeping and tapping, then try the recommended settings next to the basic ones and keep what feels best.
- **Every button is yours.** Clicks, shortcuts, scrolling, precision mode, opening files. One button can act as a Ctrl key for the tablet, giving all the others a second job, and pressing twice can do something else again.
- **Circle menu.** Hold a button, flick toward Copy, Paste or anything you put there, let go.
- **Tells you when you're running out of tablet** with a small arc by the cursor.
- **Tablet check** finds dead spots, a choppy signal, shake and conflicting drivers.
- **Keeps your settings** through updates and reinstalls. Updates install themselves; you can turn that off.

## Will my tablet work?

Penchant knows how to talk to about 360 tablets from Wacom, Huion, XP-Pen, Gaomon, VEIKK, UGEE, Parblo and others,
thanks to the measurements collected by [OpenTabletDriver](https://github.com/OpenTabletDriver/OpenTabletDriver).

It has only been **tested on a VEIKK VK430 V2** so far. Reports from other tablets, good or bad, are the most useful
thing you can contribute: [tell me about yours](https://github.com/the-decrypter/Penchant/issues/new?template=tablet.yml).

A few older tablets need a different USB driver before any program can read them. Penchant doesn't install one.

## Installing

Run the setup file. Windows may say the publisher is unknown, because the installer isn't signed yet: choose
*More info*, then *Run anyway*. If you'd rather check first, the release page shows the file's SHA-256, and every
release is built from this repository [by GitHub](.github/workflows/release.yml), not on someone's PC.

Close or uninstall other tablet drivers first. Two at once fight over the cursor.

To remove it, use *Installed apps* in Windows. Your settings stay in `%APPDATA%\Penchant` in case you come back.

## Privacy

No account, no analytics. The only connection it makes is to GitHub, to look for updates, and you can turn that off.
The [privacy policy](PRIVACY.md) has the details.

## Code signing policy

Releases aren't signed yet. The plan is to use SignPath's program for open source projects, under these terms:

- Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).
- Committers, reviewers and approvers: [the-decrypter](https://github.com/the-decrypter).
- Only installers built by GitHub from this repository get signed, and each one is approved by hand.
- Privacy: see the [privacy policy](PRIVACY.md).

## osu!

Pick the **osu!** profile, or let Penchant switch when the game opens. Turn off *Raw input* in the game's settings.

If you only want the lowest possible latency for osu!, OpenTabletDriver is excellent and does more there. Penchant is
for people who want to use the tablet for everything else as well.

## Building

```powershell
git clone https://github.com/the-decrypter/Penchant
cd Penchant
.\build.ps1
```

There is nothing to install first: it uses the C# compiler that comes with Windows. `.\build.ps1 -Installer` also
makes the setup file and needs [Inno Setup](https://jrsoftware.org/isinfo.php). See [CONTRIBUTING](CONTRIBUTING.md).

## License

[GPL-3.0](LICENSE). Tablet data and report formats come from OpenTabletDriver, see [third-party notices](THIRD-PARTY.md).
