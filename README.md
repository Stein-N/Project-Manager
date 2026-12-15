# MC Mod Project Manager

Desktop tool for Minecraft mod projects in `<master>/<Minecraft version>/<project>`: git worktrees (one shared
repository per mod), changelogs (drafts by Claude Code) and a cleanup of the Gradle caches. Runs on Windows and Linux
(including Wayland).

## Structure

| Project | Content |
|---------|---------|
| `src/ProjectManager.Core` | All logic: projects, git, worktrees, changelog, Gradle cache cleanup, Claude, updates |
| `src/ProjectManager` | The app ([Avalonia](https://avaloniaui.net/)): user interface in the IntelliJ New UI style, tray icon, autostart, single instance, log window |
| `tests/ProjectManager.Core.Tests` | Tests of the logic (xUnit; they need git on the PATH) |
| `packaging` | deb package, AppImage, tar.gz, Flatpak and Windows installer |

Settings are stored in `~/.mc-project-manager/config.properties` (the same file the former Java and Rust versions
used, so an existing setup is taken over).

## Development

Requirements: the [.NET 10 SDK](https://dotnet.microsoft.com/download) and git.

```sh
dotnet test                                   # logic tests
dotnet run --project src/ProjectManager       # the app
```

Release build of one self-contained program file (no .NET installation needed on the target):

```sh
dotnet publish src/ProjectManager -r linux-x64 -c Release --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish    # or -r win-x64
packaging/linux/build-deb.sh publish/project-manager <version> dist
packaging/linux/build-appimage.sh publish/project-manager <version> dist
packaging/linux/build-tarball.sh publish/project-manager <version> dist
```

Debug builds can open a project tab or a dialog right at the start, to look at a view without clicking:
`PM_SELECT=<project folder> PM_TAB=Changelog` and `PM_DIALOG=settings` (also `clone`, `commit`, `cleanup`, `env`, `log` …);
`PM_NO_SINGLE_INSTANCE=1` runs it beside an already running instance.

## Releases

Raising `<Version>` in `Directory.Build.props` on `main` builds Windows and Linux on GitHub Actions and creates the
release (`.github/workflows/release.yml`) with the Windows installer, the deb package and
`Project-Manager-windows-x64.exe`. The built-in updater downloads the latter on Windows and the deb package on Linux –
the same file names as before, so installations of the former Rust version update to this one.

The AppImage, the tar.gz archive, the plain Linux program file and the Flatpak are no longer part of the releases, so
installations of these get no further updates. The scripts in `packaging` still build them locally.

### Flatpak

The sandbox is open on purpose: git, Gradle, Claude, IntelliJ, the terminal and links run on the host through
`flatpak-spawn --host` (`src/ProjectManager.Core/Host.cs`), with the PATH of a login shell, and the app reads and
writes project folders anywhere. Settings stay in `~/.mc-project-manager`, so switching from another package keeps them.

Build it locally (needs `flatpak-builder` and `org.freedesktop.Platform`/`Sdk` 25.08 from Flathub):
`packaging/flatpak/build-flatpak.sh publish/project-manager <version> site dist`.
