# Changelog

## Unreleased — ARMY Core backend separation
- Moved runtime executable selection, working-directory selection and CLI argument construction behind the runtime backend contract.
- Added runtime preflight checks for both required compatibility executables before a launch plan can be created.
- Updated the WPF host to execute only the launch specification returned by ARMY Core.
- Hardened game executable discovery: preserve filesystem roots, skip reparse points, and traverse the selected directory tree once.

## Unreleased — Runtime integration preview
- Reworked the main launcher interface with a cleaner dark/violet layout.
- Replaced 32-bit WMI video-memory reporting with DXGI dedicated-memory detection.
- Added on-demand download of the selected stable compatibility runtime from its official release host.
- Added SHA-256 verification against the upstream release checksum before extraction.
- Added automatic configuration of the selected game folder in the runtime's portable launcher configuration.
- Added documented Full-mode offline shader preparation.
- Added runtime launcher handoff; remaining shaders are compiled by the runtime as gameplay needs them.
- Clarified that ARMY does not include game files and that the supported runtime has its own license.
