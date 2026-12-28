# Contributing

## Reporting on a tablet

Open *Penchant > General > Check my tablet*, scribble until the grid is full, and paste the report into a
[tablet issue](https://github.com/the-decrypter/Penchant/issues/new?template=tablet.yml). Reports that everything works count too.

## Code

`.\build.ps1` builds the app and runs the tests. The compiler is the one in Windows, which means C# 5: no string
interpolation, no `?.`, no expression-bodied members. In exchange, anyone can build it in seconds.

| Folder | What's there |
| --- | --- |
| `src/Tablets` | Finding a tablet, waking it up, reading its reports |
| `src/Core` | Turning pen positions into movement and clicks. No Windows calls, fully covered by tests |
| `src/Windows` | Sending input, asking Windows about monitors and apps |
| `src/Ui` | The panel, setup, tablet check and on-screen hints |
| `src/Update` | Looking for new releases |

Changes to how the pen feels need a test in `tests/Runner.cs`. `build\Tests.exe --screens build\screens` draws every
page to a PNG, which is handy for checking layouts.

## Adding a tablet

If OpenTabletDriver supports it, run `tools\update-tablets.ps1` against a fresh checkout. If it doesn't, please add it
there first, so both projects benefit.

## Releasing

Change `VERSION` and `CHANGELOG.md`, commit, then push a tag such as `v1.2.0`. GitHub builds and publishes the rest,
and installed copies update themselves within a day.
