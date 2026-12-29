# Legal notice

## Apology and experimental purpose

We sincerely apologize to Rockstar Games, Take-Two Interactive, and everyone involved in creating Grand Theft Auto VI if this project causes confusion or concern. ARMY is an independent experiment created for software-development research and experimentation, including exploration of AI-assisted development workflows. It is not intended to impersonate, replace, or claim endorsement from the game's creators. The project makes no claim to ownership of Grand Theft Auto VI or any associated intellectual property.

## Independent project

ARMY is an independent, unofficial community software project. It is not affiliated with, endorsed by, sponsored by, or approved by Rockstar Games, Rockstar North, or Take-Two Interactive.

## Game ownership and trademarks

Grand Theft Auto VI, the Grand Theft Auto series, Rockstar Games names and marks, and associated game content are owned by their respective rights holders, including Rockstar Games and Take-Two Interactive. ARMY does not own the rights to these works, and this project does not claim ownership of them.

All trademarks, logos, names, artwork, characters, audio, software, and other proprietary materials remain the property of their respective owners. Any use of names is for identification and compatibility context only.

## Distribution and user responsibility

ARMY does not include, host, or distribute GTA VI game files or proprietary Rockstar assets. ARMY does not provide a game license, bypass DRM, defeat access controls, or circumvent technical protections. Users must obtain the supported game files legally and comply with applicable terms and laws.

The runtime integration is intended for supported Xbox Series game files. It does not turn an unsupported game build into a supported one and does not imply an official Rockstar PC release.

## Third-party runtime

### Scope of the third-party runtime

The current experimental integration uses **Vodka Continued 1.1.3 Stable** as a separate compatibility backend, not as the ARMY launcher or the ARMY project engine. It is used for a limited set of backend responsibilities: (1) the compatibility/translation layer required to attempt to run supported Xbox Series game files on Windows, (2) launching the supported game build, and (3) its own shader-preparation and runtime shader-compilation pipeline. These functions are currently delegated to the third-party backend; ARMY does not claim to have independently implemented console-to-Windows game compatibility.

The ARMY project's own code provides the desktop interface, hardware detection, game-folder and executable discovery, settings and profile management, orchestration of the setup and shader-preparation workflow, save workspace, backups and local diagnostics. This is the boundary between ARMY-developed functionality and the external compatibility backend; it is not a claim that the current build has its own replacement for the backend's game-translation technology.

Vodka Continued is not developed, owned, or maintained by ARMY, Rockstar Games, or Take-Two Interactive. When runtime setup is requested, ARMY downloads it from its official upstream release host, verifies the archive against the SHA-256 checksum published with that release, and manages its setup and launch through the ARMY interface. The component remains under its authors' **GPL-3.0-or-later** license; its source, copyright notices and license are maintained by its authors at the upstream project. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

ARMY's own source code and interface are independent and separately licensed under MIT.

## No warranty

ARMY is provided "as is", without warranties of any kind, to the maximum extent permitted by law. The project is experimental software. Always keep independent backups of game saves and important files. The developers are not responsible for lost progress, corrupted saves, incompatibilities, or damage resulting from use of the software, to the extent permitted by law.
