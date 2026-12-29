# Third-party notices

## Vodka Continued 1.1.3 Stable

- Project: https://git.gtahub.st/ClemEsBot1/vodka-continued
- Official release: https://git.gtahub.st/ClemEsBot1/vodka-continued/releases/tag/vodka-continued-1.1.3
- Windows package: `vodka-continued-win64.zip`
- License: GNU General Public License v3.0 or later (GPL-3.0-or-later).
- Copyright and authorship: remain with the upstream project authors and contributors. See the upstream LICENSE and credits for full notices.

### What ARMY delegates to this component

The current ARMY integration uses Vodka Continued only as its compatibility backend for these tasks:

1. Providing the compatibility/translation layer used to attempt execution of supported Xbox Series game files on Windows.
2. Starting the supported game build.
3. Running its own offline shader-preparation and in-game shader-compilation pipeline.

The ARMY project separately implements its launcher interface, hardware and game-folder detection, settings and profile management, setup orchestration, save workspace, backups and local diagnostics. ARMY does not claim that its own code replaces the runtime's console-to-Windows compatibility layer.

ARMY does not bundle this runtime in its own release archive. When the user requests installation, ARMY downloads the runtime package directly from the official release host and checks its SHA-256 digest against the checksum file published alongside that release before extracting it.

The runtime is a separate program. Its source code, license text, notices, and third-party library licenses are available from the upstream project. This notice does not replace or alter those upstream license terms.

## ARMY

ARMY's own source code is licensed under the MIT License. This does not grant rights to any game content, third-party software, names, or trademarks.
