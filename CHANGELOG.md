# Changelog

## Unreleased — Runtime integration preview
- Reworked the main launcher interface with a cleaner dark/violet layout.
- Replaced 32-bit WMI video-memory reporting with DXGI dedicated-memory detection.
- Added on-demand download of the selected stable compatibility runtime from its official release host.
- Added SHA-256 verification against the upstream release checksum before extraction.
- Added automatic configuration of the selected game folder in the runtime's portable launcher configuration.
- Added documented Full-mode offline shader preparation.
- Added runtime launcher handoff; remaining shaders are compiled by the runtime as gameplay needs them.
- Clarified that ARMY does not include game files and that the supported runtime has its own license.
