# ARMY

**ARMY** is a Windows desktop companion for GTA VI compatibility research and system diagnostics.

## Current preview

- Borderless WPF desktop interface.
- Violet Night, Cyber Blue, Sunset, Emerald, Light and OLED Black themes.
- Russian and English interface.
- Basic Windows, CPU, GPU and physical memory detection.
- Local application log at `%LOCALAPPDATA%\ARMY\logs\army.log`.
- GitHub Actions build for Windows x64.

## Download the preview

Open the repository's **Actions** tab, select **Build ARMY for Windows**, and download the `ARMY-Windows-x64` artifact from a successful run.

The artifact is a self-contained application executable, not yet a signed installer.

## Build

The project targets .NET 8 WPF. GitHub Actions publishes a self-contained Windows x64 build on every push to `main`.

## Scope and safety

ARMY does not distribute GTA VI game files, bypass Rockstar protections or bundle third-party executable ports. Compatibility integrations will only be added after their sources and releases can be verified. Always review third-party software before running it.

## Status

Early preview (0.1.0). The project is under active development.

## License

MIT. See [LICENSE](LICENSE).
