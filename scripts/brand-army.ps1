$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..\vendor\vodka-continued'
$root = [IO.Path]::GetFullPath($root)
if (-not (Test-Path (Join-Path $root 'launcher\src-tauri\tauri.conf.json'))) {
    throw "Vodka Continued source submodule is missing: $root"
}

# Change only presentation metadata. Keep runtime filenames, protocol markers,
# settings keys and paths untouched because the game core depends on them.
$configPath = Join-Path $root 'launcher\src-tauri\tauri.conf.json'
$config = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json
$config.productName = 'ARMY'
$config.identifier = 'com.imarmy.army'
foreach ($window in $config.app.windows) { $window.title = 'ARMY' }
$config.bundle.publisher = 'ARMY'
$config.bundle.copyright = 'ARMY community build; includes Vodka Continued contributors code under GPL-3.0-or-later'
$config.app.windows[0].backgroundColor = '#090611'
$config | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $configPath -Encoding UTF8

$shellPath = Join-Path $root 'launcher\src\shell.ts'
$shell = Get-Content -LiteralPath $shellPath -Raw -Encoding UTF8
$shell = $shell.Replace('>Vodka Continued</b>', '>ARMY</b>')
Set-Content -LiteralPath $shellPath -Value $shell -Encoding UTF8

# Localized strings: replace brand names in VALUES only, never translation keys.
$localeDir = Join-Path $root 'launcher\src\locales'
Get-ChildItem -LiteralPath $localeDir -Filter '*.ts' -File | ForEach-Object {
    $lines = Get-Content -LiteralPath $_.FullName -Encoding UTF8
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        $separator = $line.IndexOf(': "')
        if ($separator -lt 0) { continue }
        $end = $line.LastIndexOf('"')
        if ($end -le $separator + 3) { continue }
        $prefix = $line.Substring(0, $separator + 3)
        $value = $line.Substring($separator + 3, $end - ($separator + 3))
        $suffix = $line.Substring($end)
        $value = $value.Replace('Vodka Continued', 'ARMY').Replace('VODKA', 'ARMY')
        $lines[$i] = $prefix + $value + $suffix
    }
    Set-Content -LiteralPath $_.FullName -Value $lines -Encoding UTF8
}

$iconPath = Join-Path $root 'launcher\public\brand\icon.svg'
$icon = @'
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" role="img" aria-label="ARMY">
 <defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop stop-color="#e5cfff"/><stop offset=".48" stop-color="#9b55f5"/><stop offset="1" stop-color="#35105f"/></linearGradient></defs>
 <rect x="8" y="8" width="240" height="240" rx="56" fill="#10091d" stroke="#8f4be5" stroke-width="5"/>
 <path d="M43 139C49 79 87 46 128 46s80 34 85 94l-13 25H56z" fill="url(#g)" stroke="#d7b6ff" stroke-width="5"/>
 <path d="M39 141c46-18 133-18 178 0l-12 33c-48-15-107-15-154 0z" fill="#1c1030" stroke="#a76bfa" stroke-width="6"/>
 <path d="M128 76l10 23 25 3-19 17 5 25-21-13-21 13 5-25-19-17 25-3z" fill="#f3e7ff"/>
 <path d="M62 179c39-15 93-15 132 0l-22 38H84z" fill="#090611" stroke="#5d3287" stroke-width="5"/>
</svg>
'@
Set-Content -LiteralPath $iconPath -Value $icon -Encoding UTF8


# Apply the permanent ARMY black/violet palette to the default theme.
$oldColors = @('#2a0f45','#34154f','#431c5e','#522570','#57306f','#8a5aa6','#fff4e8','#d9b6dd','#b08cbd','#ffb64d','#6ee7b0','#ffdf7a','#ff9aa8')
$newColors = @('#090611','#120b20','#1b1030','#281743','#392653','#69439a','#f5edff','#cbb8e8','#9880b7','#a56aff','#65e6b1','#ffc66d','#ff718d')
foreach ($relative in @('launcher\src\theme.css','launcher\src\palette.ts')) {
    $path = Join-Path $root $relative
    $content = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    for ($i = 0; $i -lt $oldColors.Count; $i++) {
        $content = $content.Replace($oldColors[$i], $newColors[$i])
    }
    if ($relative.EndsWith('palette.ts')) {
        $content = $content.Replace("name: 'Sunset'", "name: 'ARMY Violet'").Replace("tagline: 'Evening sky, amber to violet'", "tagline: 'Black violet, electric purple'")
    }
    Set-Content -LiteralPath $path -Value $content -Encoding UTF8
}

# Brand all displayed English fallback strings as well as translated strings.
$i18nPath = Join-Path $root 'launcher\src\i18n.ts'
$i18n = Get-Content -LiteralPath $i18nPath -Raw -Encoding UTF8
$i18n = $i18n.Replace(
    "const text = Object.hasOwn(messages, source) ? messages[source] : source",
    "const text = (Object.hasOwn(messages, source) ? messages[source] : source).replaceAll('Vodka Continued', 'ARMY').replaceAll('VODKA', 'ARMY')"
)
Set-Content -LiteralPath $i18nPath -Value $i18n -Encoding UTF8

# Regenerate the actual Windows window/application icon from the ARMY helmet SVG.
$magick = Get-Command magick -CommandType Application -ErrorAction SilentlyContinue
if (-not $magick) { throw 'ImageMagick (magick.exe) is required to generate the ARMY Windows icon.' }
& $magick.Source (Join-Path $root 'launcher\\public\\brand\\icon.svg') -background none -define icon:auto-resize=256,128,64,48,32,16 (Join-Path $root 'launcher\src-tauri\icons\\icon.ico')
if ($LASTEXITCODE -ne 0) { throw 'Failed to generate the ARMY Windows icon.' }


# Replace the source README in the distributable with ARMY-specific setup guidance.
$readme = @'
# ARMY — Windows Game Launcher

ARMY is a community-branded launcher and runtime distribution based on Vodka Continued 1.1.3. It is not affiliated with Rockstar Games or Take-Two Interactive.

## Install
1. Extract the entire archive to a writable folder.
2. Keep all folders (especially native and shader-replace) beside the executables.
3. Start ARMY.exe.
4. Select your legally obtained supported game installation in the launcher and follow its preparation checks.

The runtime executable is distributed as ARMY-CORE.exe. The optional native renderer is ARMY-NATIVE-FPS.exe.

## System
Windows 11 x64, supported DirectX 12 GPU and current drivers. The optional native renderer requires a supported RTX 30+ or Radeon RX 7000+ class GPU and the exact supported game build; it is experimental. The default renderer remains available when native renderer prerequisites are not met. No FPS guarantee is made.

## Credits and license
This distribution includes modified source from Vodka Continued and its contributors, licensed under GPL-3.0-or-later. Upstream: https://git.gtahub.st/ClemEsBot1/vodka-continued
Community source mirror: https://github.com/tomchali/vodka-continued-zh
See LICENSE, native/NOTICE.md, native/CREDITS.md and native/THIRD-PARTY-LICENSES.txt for required notices. Corresponding modified source is provided in the ARMY repository and its pinned source submodule.
'@
Set-Content -LiteralPath (Join-Path $root 'README.md') -Value $readme -Encoding UTF8
Copy-Item -LiteralPath (Join-Path $root 'CHANGELOG-upstream.md') -Destination (Join-Path $root 'CHANGELOG.md') -Force


# Keep upstream self-updates disabled until ARMY publishes signed, tested releases.
$platformPath = Join-Path $root 'launcher\src-tauri\src\\platform\\mod.rs'
$platform = Get-Content -LiteralPath $platformPath -Raw -Encoding UTF8
$platform = $platform.Replace('pub(crate) const UPDATES: bool = cfg!(windows);', 'pub(crate) const UPDATES: bool = false;')
$platform = $platform.Replace('archive: "vodka-continued-win64.zip"', 'archive: "ARMY-Windows-x64.zip"')
Set-Content -LiteralPath $platformPath -Value $platform -Encoding UTF8


$configRsPath = Join-Path $root 'launcher\\src-tauri\\src\\config.rs'
$configRs = Get-Content -LiteralPath $configRsPath -Raw -Encoding UTF8
$configRs = $configRs.Replace('outside the VODKA source tree', 'outside the ARMY source tree')
$configRs = $configRs.Replace('Check the VODKA core in Settings', 'Check the ARMY runtime in Settings')
Set-Content -LiteralPath $configRsPath -Value $configRs -Encoding UTF8

$mainRsPath = Join-Path $root 'launcher\src-tauri\src\\main.rs'
$mainRs = Get-Content -LiteralPath $mainRsPath -Raw -Encoding UTF8
$mainRs = $mainRs.Replace('("project", "https://git.gtahub.st/ClemEsBot1/vodka-continued")', '("project", "https://github.com/imArmy/ARMY")')
$mainRs = $mainRs.Replace('("releases", "https://git.gtahub.st/ClemEsBot1/vodka-continued/releases")', '("releases", "https://github.com/imArmy/ARMY/releases")')
$mainRs = $mainRs.Replace('Check the VODKA core', 'Check the ARMY runtime').Replace('Stop VODKA before installing an update', 'Stop ARMY before installing an update').Replace('Stop the current VODKA operation', 'Stop the current ARMY operation').Replace('VODKA Launcher failed to start', 'ARMY failed to start')
Set-Content -LiteralPath $mainRsPath -Value $mainRs -Encoding UTF8

# Frontend labels and fallback strings are branded consistently across all locales.
Get-ChildItem -LiteralPath (Join-Path $root 'launcher\\src') -Recurse -Filter '*.ts' -File | ForEach-Object {
    $content = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8
    $content = $content.Replace('Vodka Continued', 'ARMY').Replace('VODKA', 'ARMY')
    Set-Content -LiteralPath $_.FullName -Value $content -Encoding UTF8
}

# Backend diagnostics may still originate in the unmodified runtime. Brand them
# before the English fast path so no upstream name leaks into visible errors.
$backendTextPath = Join-Path $root 'launcher\\src\\backend-text.ts'
$backendText = Get-Content -LiteralPath $backendTextPath -Raw -Encoding UTF8
$backendReplacement = 'export function backendText(source: string): string {' + [Environment]::NewLine + "  source = source.replaceAll('Vodka Continued', 'ARMY').replaceAll('VODKA', 'ARMY').replaceAll('vodka-continued-win64.zip', 'ARMY-Windows-x64.zip')"
$backendText = $backendText.Replace('export function backendText(source: string): string {', $backendReplacement)
Set-Content -LiteralPath $backendTextPath -Value $backendText -Encoding UTF8


# Carry the ARMY brand and palette into the in-game F9/F10 overlay.
$overlayBrandFiles = @(
    'crates\\larp-overlay\\src\\perf\\draw.rs',
    'crates\\larp-overlay\\src\\settings\\draw.rs',
    'crates\\larp-overlay\\assets\\zh.tsv'
)
foreach ($relative in $overlayBrandFiles) {
    $path = Join-Path $root $relative
    $content = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $content = $content.Replace('Vodka Continued', 'ARMY').Replace('VODKA', 'ARMY')
    Set-Content -LiteralPath $path -Value $content -Encoding UTF8
}
$overlayThemePath = Join-Path $root 'crates\\larp-overlay\\src\\theme.rs'
$overlayTheme = Get-Content -LiteralPath $overlayThemePath -Raw -Encoding UTF8
$overlayOld = @('0x2a0f45','0x34154f','0x431c5e','0x522570','0x57306f','0x8a5aa6','0xfff4e8','0xd9b6dd','0xb08cbd','0xffb64d','0x6ee7b0','0xffdf7a','0xff9aa8','0xff6f86','0x5b2180','0xe8437f','0xff9150')
$overlayNew = @('0x090611','0x120b20','0x1b1030','0x281743','0x392653','0x69439a','0xf5edff','0xcbb8e8','0x9880b7','0xa56aff','0x65e6b1','0xffc66d','0xff718d','0xb58aff','0x1c0c36','0x55218a','0x9b55f5')
for ($i = 0; $i -lt $overlayOld.Count; $i++) {
    $overlayTheme = $overlayTheme.Replace($overlayOld[$i], $overlayNew[$i])
}
Set-Content -LiteralPath $overlayThemePath -Value $overlayTheme -Encoding UTF8


# Replace the upstream overlay glyph with the ARMY purple helmet mark.
$widgetsPath = Join-Path $root 'crates\\larp-overlay\\src\\widgets.rs'
$widgets = Get-Content -LiteralPath $widgetsPath -Raw -Encoding UTF8
$logoReplacement = @'
pub fn logo(canvas: &mut Canvas, at: Point, size: f32) {
    if !size.is_finite() || size <= 0.0 {
        return;
    }
    let square = Rect::new(at.x, at.y, size, size);
    let unit = size / 256.0;
    let p = |x: f32, y: f32| Point::new(at.x + x * unit, at.y + y * unit);

    canvas.rounded(square, size * 0.22, Rgb::hex(0x10091d));
    canvas.outline(square, size * 0.22, (size * 0.02).max(0.7), Rgb::hex(0x8f4be5));
    canvas.polygon(&[
        p(43.0, 139.0), p(48.0, 107.0), p(63.0, 80.0), p(87.0, 61.0),
        p(111.0, 51.0), p(128.0, 48.0), p(145.0, 51.0), p(169.0, 61.0),
        p(193.0, 80.0), p(208.0, 107.0), p(213.0, 139.0),
    ], Rgb::hex(0x9b55f5));
    canvas.polygon(&[
        p(57.0, 124.0), p(73.0, 86.0), p(104.0, 64.0), p(125.0, 57.0),
        p(116.0, 112.0), p(84.0, 119.0),
    ], Rgb::hex(0xb58aff));
    canvas.polygon(&[
        p(39.0, 139.0), p(82.0, 128.0), p(128.0, 124.0), p(174.0, 128.0),
        p(217.0, 139.0), p(205.0, 166.0), p(51.0, 166.0),
    ], Rgb::hex(0x1c1030));
    canvas.line(&[p(48.0, 140.0), p(128.0, 126.0), p(208.0, 140.0)], (size * 0.025).max(0.8), Rgb::hex(0xd7b6ff));
    canvas.polygon(&[
        p(62.0, 168.0), p(194.0, 168.0), p(178.0, 215.0), p(78.0, 215.0),
    ], Rgb::hex(0x090611));
    canvas.polygon(&[
        p(128.0, 70.0), p(137.0, 94.0), p(163.0, 97.0), p(143.0, 114.0),
        p(149.0, 140.0), p(128.0, 126.0), p(107.0, 140.0), p(113.0, 114.0),
        p(93.0, 97.0), p(119.0, 94.0),
    ], Rgb::hex(0xf3e7ff));
}
'@
$logoStart = $widgets.IndexOf('pub fn logo(canvas: &mut Canvas, at: Point, size: f32) {')
$logoEnd = $widgets.IndexOf('/// `theme` for what lies on the pills of the evening sky.', $logoStart)
if ($logoStart -lt 0 -or $logoEnd -lt $logoStart) { throw 'Could not locate the upstream overlay logo function.' }
$updatedWidgets = $widgets.Substring(0, $logoStart) + $logoReplacement + "`r`n" + $widgets.Substring($logoEnd)
Set-Content -LiteralPath $widgetsPath -Value $updatedWidgets -Encoding UTF8

Write-Host 'ARMY branding applied to launcher metadata, shell header, localized visible brand strings and launcher icon.'

# The upstream release script pins the shader-pack fingerprint for its own DXC build.
# CI may produce different valid DXIL bytes with a newer DXC. Re-pin the launcher
# to the exact pack produced in this same build, then rebuild the launcher so its
# runtime integrity check matches the files packaged beside it.
$releaseScriptPath = Join-Path $root 'scripts\\build-release.ps1'
$releaseScript = Get-Content -LiteralPath $releaseScriptPath -Raw -Encoding UTF8
$oldCheck = @'
if ($actualShaderPack -cne $pinnedShaderPack) {
    throw "SHADER_PACK_SHA256 in '$pcsetupPath' ($pinnedShaderPack) disagrees with compiled shader-replace ($actualShaderPack). Update SHADER_PACK_SHA256 before packaging."
}
'@
$newCheck = @'
if ($actualShaderPack -cne $pinnedShaderPack) {
    $pcsetupText = Get-Content -Raw -LiteralPath $pcsetupPath
    $fingerprintPattern = 'const SHADER_PACK_SHA256: &str = "[0-9a-f]{64}";'
    $fingerprintReplacement = 'const SHADER_PACK_SHA256: &str = "' + $actualShaderPack + '";'
    $updatedPcsetupText = [regex]::Replace($pcsetupText, $fingerprintPattern, $fingerprintReplacement)
    if ($updatedPcsetupText -ceq $pcsetupText) {
        throw 'Could not find the exact SHADER_PACK_SHA256 declaration to update.'
    }
    $pcsetupText = $updatedPcsetupText
    if ($pcsetupText -notmatch [regex]::Escape($actualShaderPack)) {
        throw 'Failed to update launcher shader-pack fingerprint.'
    }
    Set-Content -LiteralPath $pcsetupPath -Value $pcsetupText -Encoding UTF8
    $launcherEnv = @{
        RUSTFLAGS = $null
        CARGO_ENCODED_RUSTFLAGS = $remap -join [char]31
        CARGO_TARGET_DIR = $launcherTargetDir
        VODKA_BUILD_ID = $buildId
    }
    Invoke-Build (Join-Path $launcherDir 'src-tauri') $launcherEnv {
        cargo build --release --locked
    }
    Assert-BuildId 'vodka-continued-launcher.exe' ([IO.File]::ReadAllBytes($launcherExe)) $buildId
    Assert-ReleaseMark ([IO.File]::ReadAllBytes($launcherExe)) $version
}
'@
if (-not $releaseScript.Contains($oldCheck)) { throw 'Could not locate upstream shader fingerprint check for safe patch.' }
$releaseScript = $releaseScript.Replace($oldCheck, $newCheck)
Set-Content -LiteralPath $releaseScriptPath -Value $releaseScript -Encoding UTF8


# ARMY public interface defaults: Russian first, four official ARMY palettes.
$mainPath = Join-Path $root 'launcher\src\main.ts'
$main = Get-Content -LiteralPath $mainPath -Raw -Encoding UTF8
$oldLanguageInit = "await setLanguage(state.config.language, state.boot.systemLanguage).catch(() => setLanguage('en', null))"
$newLanguageInit = @'
if (state.config.language === 'auto') {
    state.config.language = 'ru'
    void saveConfig().catch(() => {})
}
await setLanguage(state.config.language, state.boot.systemLanguage).catch(() => setLanguage('ru', null))
'@
if (-not $main.Contains($oldLanguageInit)) { throw 'Could not locate launcher language initialization.' }
$main = $main.Replace($oldLanguageInit, $newLanguageInit.Trim())
Set-Content -LiteralPath $mainPath -Value $main -Encoding UTF8

# Apply the recommended ARMY graphics tier once on a clean graphics setup.
# Explicit saved graphics overrides and custom budgets are always preserved.
$main = Get-Content -LiteralPath $mainPath -Raw -Encoding UTF8
$oldGraphicsImport = "import { applyConsoleProfile, applyPreset, smartFrameGeneration } from './graphics-presets'"
$newGraphicsImport = "import { applyConsoleProfile, applyGraphicsPreset, applyPreset, graphicsPresets, recommendedTier, smartFrameGeneration } from './graphics-presets'"
if (-not $main.Contains($oldGraphicsImport)) { throw 'Could not locate graphics preset imports for safe auto-apply patch.' }
$main = $main.Replace($oldGraphicsImport, $newGraphicsImport)
$autoApplyAnchor = "  const hardware = detectHardware().catch(error => setNotice(error, true))"
$autoApplyCode = @'
  const hardware = detectHardware().catch(error => setNotice(error, true))
  // Only initialize graphics automatically when the player has no saved
  // graphics overrides or custom runtime budgets. Never overwrite their choices.
  void Promise.all([settings, hardware]).then(() => {
    if (!state.settingsLoaded || state.hardwarePending || !state.hardware || !state.config.paths.dataDir) return
    const keys = Object.keys(graphicsPresets()[0]?.settings ?? {})
    const hasSavedGraphics = keys.some(key => {
      const value = state.values[key]
      return value != null && value !== 'default'
    })
    const hasCustomBudgets = state.config.launch.cardBudget != null || state.config.launch.streamBudget != null
    if (!hasSavedGraphics && !hasCustomBudgets) {
      const recommended = recommendedTier()
      if (recommended) applyGraphicsPreset(recommended.id)
    }
  }).catch(error => setNotice(error, true))
'@
if ([regex]::Matches($main, [regex]::Escape($autoApplyAnchor)).Count -ne 1) { throw 'Could not uniquely locate hardware detection startup hook.' }
$main = $main.Replace($autoApplyAnchor, $autoApplyCode.TrimEnd())
Set-Content -LiteralPath $mainPath -Value $main -Encoding UTF8

# Four supported presets reuse the runtime's existing preset IDs, so switching
# themes changes only presentation and cannot invalidate saved runtime settings.
$palettePath = Join-Path $root 'launcher\src\palette.ts'
$palette = Get-Content -LiteralPath $palettePath -Raw -Encoding UTF8
$paletteStart = $palette.IndexOf('export const PALETTE_PRESETS: PalettePreset[] = [')
$markerIndex = $palette.IndexOf('// Preserve saved palettes', $paletteStart)
$paletteEnd = $palette.LastIndexOf(']', $markerIndex)
if ($paletteStart -lt 0 -or $markerIndex -lt 0 -or $paletteEnd -lt $paletteStart) { throw 'Could not locate palette preset list.' }
$armyPalettes = @'
const armyPalette = (
  bg: string, elevated: string, surface: string, hover: string,
  border: string, borderStrong: string, fg: string, muted: string,
  subtle: string, accent: string, accentFg: string, ok: string,
  warn: string, danger: string,
): Record<string, string> => ({
  bg, 'bg-elevated': elevated, surface, 'surface-hover': hover,
  border, 'border-strong': borderStrong, fg, 'fg-muted': muted,
  'fg-subtle': subtle, accent, 'accent-fg': accentFg, ok, warn, danger,
})

export const PALETTE_PRESETS: PalettePreset[] = [
  {
    id: 'ember', backendPreset: 'ember', name: 'Violet Night',
    tagline: 'Black and deep electric violet', scheme: 'dark',
    tokens: armyPalette('#090611','#120b20','#1b1030','#281743','#392653','#69439a','#f5edff','#cbb8e8','#9880b7','#a56aff','#ffffff','#65e6b1','#ffc66d','#ff718d'),
  },
  {
    id: 'obsidian', backendPreset: 'obsidian', name: 'Cyber Blue',
    tagline: 'Graphite with electric blue', scheme: 'dark',
    tokens: armyPalette('#080d16','#101827','#172337','#20324b','#2c4564','#4776a8','#edf6ff','#b3c9e2','#819bb9','#4aa3ff','#06111f','#65e6b1','#ffc66d','#ff718d'),
  },
  {
    id: 'vice', backendPreset: 'vice', name: 'Sunset',
    tagline: 'Dark graphite and warm sunset orange', scheme: 'dark',
    tokens: armyPalette('#100a0a','#1c1110','#291815','#392019','#4c2b22','#87503a','#fff2e9','#e4c2ad','#b99582','#ff914d','#1b0c06','#65e6b1','#ffd166','#ff718d'),
  },
  {
    id: 'ocean', backendPreset: 'ocean', name: 'Emerald',
    tagline: 'Deep forest green and emerald light', scheme: 'dark',
    tokens: armyPalette('#07110e','#0d1d17','#14291f','#1d392b','#2b4d3a','#4d8062','#edfff4','#b5d8c3','#83ad94','#39d98a','#06170e','#65e6b1','#ffc66d','#ff718d'),
  },
]
'@
$palette = $palette.Substring(0, $paletteStart) + $armyPalettes + [Environment]::NewLine + [Environment]::NewLine + $palette.Substring($paletteEnd + 1)
Set-Content -LiteralPath $palettePath -Value $palette -Encoding UTF8

# Replace visible upstream references in launcher source and translation catalogs.
Get-ChildItem -LiteralPath (Join-Path $root 'launcher\src') -Recurse -Filter '*.ts' -File | ForEach-Object {
    $content = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8
    $content = $content.Replace('git.gtahub.st/ClemEsBot1/vodka-continued', 'github.com/imArmy/ARMY')
    $content = $content.Replace('git.gtahub.st', 'github.com/imArmy/ARMY')
    $content = $content.Replace('Check for updates (GitHub, mirror github.com/imArmy/ARMY)', 'Check for ARMY updates (GitHub)')
    Set-Content -LiteralPath $_.FullName -Value $content -Encoding UTF8
}

# Make sure all public labels in the Russian catalog use ARMY terminology.
$ruPath = Join-Path $root 'launcher\src\locales\ru.ts'
$ru = Get-Content -LiteralPath $ruPath -Raw -Encoding UTF8
$ru = $ru.Replace('VODKA', 'ARMY').Replace('Vodka Continued', 'ARMY')
$ru = $ru.Replace('vodka-continued-win64.zip', 'ARMY-Windows-x64.zip')
$ru = $ru.Replace('git.gtahub.st', 'github.com/imArmy/ARMY')
Set-Content -LiteralPath $ruPath -Value $ru -Encoding UTF8

Write-Host 'ARMY language and four-theme configuration applied.'


# Build a Russian dictionary for the in-game settings/performance overlay from
# the already translated launcher catalog. Unknown strings remain English.
$ruCatalogPath = Join-Path $root 'launcher\src\locales\ru.ts'
$ruOverlayPath = Join-Path $root 'crates\larp-overlay\assets\ru.tsv'
$ruEntries = [System.Collections.Generic.List[string]]::new()
foreach ($line in Get-Content -LiteralPath $ruCatalogPath -Encoding UTF8) {
    if ($line -match '^\s*"((?:[^"\\]|\\.)*)"\s*:\s*"((?:[^"\\]|\\.)*)",?\s*$') {
        $sourceText = [regex]::Unescape($Matches[1])
        $translatedText = [regex]::Unescape($Matches[2])
        if ($sourceText -and $translatedText -and -not $sourceText.Contains([char]9) -and -not $translatedText.Contains([char]9)) {
            $ruEntries.Add($sourceText + [char]9 + $translatedText)
        }
    }
}
if ($ruEntries.Count -lt 100) { throw "Russian overlay catalog generation returned too few entries: $($ruEntries.Count)." }
$ruEntries | Set-Content -LiteralPath $ruOverlayPath -Encoding UTF8

$overlayI18nPath = Join-Path $root 'crates\larp-overlay\src\i18n.rs'
$overlayI18n = Get-Content -LiteralPath $overlayI18nPath -Raw -Encoding UTF8
$overlayI18n = $overlayI18n.Replace('include_str!("../assets/zh.tsv")', 'include_str!("../assets/ru.tsv")')
$overlayI18n = $overlayI18n.Replace('"GPU 是瓶颈"', '"GPU is the limit"')
$overlayI18n = $overlayI18n.Replace('"已限制在 60 FPS"', '"Capped at 60 FPS"')
$overlayI18n = $overlayI18n.Replace('"显存即将耗尽，7.1 / 7.2 GB"', '"VRAM nearly full, 7.1 / 7.2 GB"')
$overlayI18n = $overlayI18n.Replace('"显示模式：无边框"', '"Display mode: Borderless"')
Set-Content -LiteralPath $overlayI18nPath -Value $overlayI18n -Encoding UTF8

Write-Host "Generated $($ruEntries.Count) Russian in-game overlay translations."


# Brand the HTML document title and first-paint splash (these are outside src/*.ts).
$indexPath = Join-Path $root 'launcher\index.html'
$index = Get-Content -LiteralPath $indexPath -Raw -Encoding UTF8
$index = $index.Replace('<title>Vodka Continued</title>', '<title>ARMY</title>')
$index = $index.Replace('alt="Vodka Continued"', 'alt="ARMY"')
$index = $index.Replace('>Vodka Continued</span>', '>ARMY</span>')
$index = $index.Replace('>VODKA</span>', '>ARMY</span>')
Set-Content -LiteralPath $indexPath -Value $index -Encoding UTF8

# Four VRAM-targeted graphics profiles. Values are existing supported controls;
# the separate live VRAM estimator still checks the complete configuration.
$graphicsPath = Join-Path $root 'launcher\src\graphics-presets.ts'
$graphics = Get-Content -LiteralPath $graphicsPath -Raw -Encoding UTF8
$profileStart = $graphics.IndexOf('const profiles = [')
$profileMarker = $graphics.IndexOf('// Detail overrides adapted', $profileStart)
$profileEnd = $graphics.LastIndexOf(']', $profileMarker)
if ($profileStart -lt 0 -or $profileMarker -lt 0 -or $profileEnd -lt $profileStart) { throw 'Could not locate graphics profile list.' }
$armyProfiles = @'
const profiles = [
  { id: 'vram-4', label: '4 GB VRAM', mode: 'ultra performance', draw: '50%', density: '40%', texture: '2 levels down',
    hint: 'Emergency low-memory profile: one-third internal resolution and reduced texture residency.' },
  { id: 'vram-6', label: '6 GB VRAM', mode: 'ultra performance', draw: '50%', density: '50%', texture: '2 levels down',
    hint: 'Low-memory profile: prioritize frame-time stability and avoid texture streaming spikes.' },
  { id: 'vram-8', label: '8 GB VRAM', mode: 'performance', draw: '70%', density: '50%', texture: '1 level down',
    hint: '30 FPS target profile for 8 GB GPUs: DLSS/FSR Performance, reduced texture pressure and crowd load.' },
  { id: 'vram-12', label: '12+ GB VRAM', mode: 'quality', draw: '100%', density: '100%', texture: 'full',
    hint: 'Higher visual quality for graphics cards with at least 12 GB VRAM.' },
]
'@
$graphics = $graphics.Substring(0, $profileStart) + $armyProfiles + [Environment]::NewLine + [Environment]::NewLine + $graphics.Substring($profileEnd + 1)
$graphics = $graphics.Replace("texture_detail: profile.id === 'max-fps' ? '1 level down' : 'full',", "texture_detail: profile.texture,")
$oldRecommended = @'
  if (bytes != null && bytes > 0 && bytes < 8.5 * 2 ** 30) return { id: 'performance', why: 'Recommended for 8 GB' }
  if (threads != null && threads > 0 && threads <= 12) return { id: 'performance', why: 'Recommended for your CPU' }
  return undefined
'@
$newRecommended = @'
  if (bytes != null && bytes > 0) {
    if (bytes < 5 * 2 ** 30) return { id: 'vram-4', why: 'Recommended for 4 GB VRAM' }
    if (bytes < 7 * 2 ** 30) return { id: 'vram-6', why: 'Recommended for 6 GB VRAM' }
    if (bytes < 10 * 2 ** 30) return { id: 'vram-8', why: 'Recommended for 8 GB VRAM' }
    return { id: 'vram-12', why: 'Recommended for 12+ GB VRAM' }
  }
  if (threads != null && threads > 0 && threads <= 12) return { id: 'vram-8', why: 'Recommended for your CPU' }
  return undefined
'@
if (-not $graphics.Contains($oldRecommended)) { throw 'Could not locate the VRAM recommendation function.' }
$graphics = $graphics.Replace($oldRecommended, $newRecommended)
Set-Content -LiteralPath $graphicsPath -Value $graphics -Encoding UTF8

# Add Russian labels for the four memory tiers to the Russian locale dictionary.
$ruPath = Join-Path $root 'launcher\src\locales\ru.ts'
$ru = Get-Content -LiteralPath $ruPath -Raw -Encoding UTF8
$ruAdditions = @'
  "4 GB VRAM": "4 ГБ видеопамяти",
  "6 GB VRAM": "6 ГБ видеопамяти",
  "8 GB VRAM": "8 ГБ видеопамяти",
  "12+ GB VRAM": "12+ ГБ видеопамяти",
  "Lowest VRAM use. Reduced texture detail, draw distance and crowd density.": "Минимальный расход видеопамяти. Снижены детализация текстур, дальность прорисовки и плотность толпы.",
  "Lightweight profile for 6 GB graphics cards.": "Облегчённый профиль для видеокарт с 6 ГБ видеопамяти.",
  "Balanced image quality and memory use for 8 GB graphics cards.": "Баланс качества изображения и расхода памяти для видеокарт с 8 ГБ видеопамяти.",
  "Higher visual quality for graphics cards with at least 12 GB VRAM.": "Повышенное качество графики для видеокарт с 12 ГБ видеопамяти и выше.",
  "Recommended for 4 GB VRAM": "Рекомендуется для 4 ГБ видеопамяти",
  "Recommended for 6 GB VRAM": "Рекомендуется для 6 ГБ видеопамяти",
  "Recommended for 8 GB VRAM": "Рекомендуется для 8 ГБ видеопамяти",
  "Recommended for 12+ GB VRAM": "Рекомендуется для 12+ ГБ видеопамяти",
'@
$ru = $ru.Replace('  "Simple": "Простая",', $ruAdditions + '  "Simple": "Простая",')
Set-Content -LiteralPath $ruPath -Value $ru -Encoding UTF8


# Give the optional native renderer an ARMY filename in the portable package.
# The Cargo crate can keep its upstream package name; the launcher and package
# are updated together so the renamed executable is still discovered correctly.
$nativeSourcePath = Join-Path $root 'launcher\src-tauri\src\process\native.rs'
$nativeSource = Get-Content -LiteralPath $nativeSourcePath -Raw -Encoding UTF8
$nativeSource = $nativeSource.Replace('pub(crate) const EXE: &str = "vodka-native.exe";', 'pub(crate) const EXE: &str = "ARMY-NATIVE-FPS.exe";')
if (-not $nativeSource.Contains('pub(crate) const EXE: &str = "ARMY-NATIVE-FPS.exe";')) { throw 'Could not update the native renderer filename in the launcher.' }
Set-Content -LiteralPath $nativeSourcePath -Value $nativeSource -Encoding UTF8

$releaseBuildPath = Join-Path $root 'scripts\build-release.ps1'
$releaseBuild = Get-Content -LiteralPath $releaseBuildPath -Raw -Encoding UTF8
$releaseBuild = $releaseBuild.Replace('$nativePrograms = @(''vodka-native.exe'',', '$nativePrograms = @(''ARMY-NATIVE-FPS.exe'',')
$releaseBuild = $releaseBuild.Replace("'native' = '^(vodka-native\.exe|", "'native' = '^(ARMY-NATIVE-FPS\.exe|")
$renameAnchor = @'
foreach ($name in $nativePrograms) {
    if (-not (Test-Path -LiteralPath (Join-Path $nativeOut $name) -PathType Leaf)) { throw "Missing native program '$name' in '$nativeOut'." }
}
'@
$renameBlock = @'
$oldNativeExe = Join-Path $nativeOut 'vodka-native.exe'
$armyNativeExe = Join-Path $nativeOut 'ARMY-NATIVE-FPS.exe'
if (Test-Path -LiteralPath $oldNativeExe -PathType Leaf) {
    if (Test-Path -LiteralPath $armyNativeExe) { throw "Both old and ARMY native renderer files exist in '$nativeOut'." }
    Rename-Item -LiteralPath $oldNativeExe -NewName 'ARMY-NATIVE-FPS.exe'
}
foreach ($name in $nativePrograms) {
    if (-not (Test-Path -LiteralPath (Join-Path $nativeOut $name) -PathType Leaf)) { throw "Missing native program '$name' in '$nativeOut'." }
}
'@
if (-not $releaseBuild.Contains($renameAnchor)) { throw 'Could not locate native packaging validation block.' }
$releaseBuild = $releaseBuild.Replace($renameAnchor, $renameBlock)
if (-not $releaseBuild.Contains("`$nativePrograms = @('ARMY-NATIVE-FPS.exe',")) { throw 'Could not update native package file list.' }
Set-Content -LiteralPath $releaseBuildPath -Value $releaseBuild -Encoding UTF8

# Keep the package instructions consistent with the new visible executable name.
$readmePath = Join-Path $root 'README.md'
$readmeText = Get-Content -LiteralPath $readmePath -Raw -Encoding UTF8
$readmeText = $readmeText.Replace('The runtime executable is retained under its required upstream filename vodka-continued.exe because the launcher and runtime use that fixed internal path. It is an implementation file, not the product name.', 'The game runtime remains an internal implementation file. The optional native renderer is distributed as ARMY-NATIVE-FPS.exe inside the native folder.')
Set-Content -LiteralPath $readmePath -Value $readmeText -Encoding UTF8


# Use product-owned executable names throughout the packaged runtime. The Rust
# Cargo package remains "larp" internally; its produced executable is copied
# under ARMY-CORE.exe and every launcher discovery/migration path matches it.
function Replace-RequiredText([string]$Path, [string]$Old, [string]$New) {
    $content = Get-Content -LiteralPath $Path -Raw -Encoding UTF8
    if (-not $content.Contains($Old)) { throw "Expected text was not found in '$Path': $Old" }
    $content = $content.Replace($Old, $New)
    Set-Content -LiteralPath $Path -Value $content -Encoding UTF8
}

# Expose installed physical RAM to the adaptive graphics recommendation.
# Windows uses GlobalMemoryStatusEx (SMBIOS modules are not always complete);
# Linux reads MemTotal from procfs. Unknown stays unknown, never guessed.
$hardwareSource = Join-Path $root 'launcher\src-tauri\src\hardware.rs'
Replace-RequiredText $hardwareSource '    pub logical_cores: usize,' @'
    pub logical_cores: usize,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub ram_bytes: Option<u64>,
'@

$windowsHardware = Join-Path $root 'launcher\src-tauri\src\platform\windows\hardware.rs'
Replace-RequiredText $windowsHardware 'fn describe(adapters: Vec<Adapter>, os: String) -> Hardware {' @'
fn physical_memory_bytes() -> Option<u64> {
    use windows::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};
    let mut status = MEMORYSTATUSEX {
        dwLength: std::mem::size_of::<MEMORYSTATUSEX>() as u32,
        ..Default::default()
    };
    // SAFETY: Windows fills the correctly sized MEMORYSTATUSEX structure.
    unsafe { GlobalMemoryStatusEx(&mut status).ok()?; }
    (status.ullTotalPhys > 0).then_some(status.ullTotalPhys)
}

fn describe(adapters: Vec<Adapter>, os: String) -> Hardware {
'@
Replace-RequiredText $windowsHardware '        logical_cores: std::thread::available_parallelism().map_or(1, usize::from),' @'
        logical_cores: std::thread::available_parallelism().map_or(1, usize::from),
        ram_bytes: physical_memory_bytes(),
'@

$linuxHardware = Join-Path $root 'launcher\src-tauri\src\platform\linux\hardware.rs'
Replace-RequiredText $linuxHardware 'fn empty_hardware() -> Hardware {' @'
fn total_memory_bytes(meminfo: &str) -> Option<u64> {
    let kib = meminfo.lines().find_map(|line| {
        let (key, value) = line.split_once(':')?;
        if key.trim() != "MemTotal" { return None; }
        value.split_whitespace().next()?.parse::<u64>().ok()
    })?;
    (kib > 0).then(|| kib.checked_mul(1024)).flatten()
}

fn empty_hardware() -> Hardware {
'@
Replace-RequiredText $linuxHardware '        logical_cores: std::thread::available_parallelism().map_or(1, usize::from),' @'
        logical_cores: std::thread::available_parallelism().map_or(1, usize::from),
        ram_bytes: None,
'@
Replace-RequiredText $linuxHardware 'fn describe(hardware: &mut Hardware, root: &Path, nvidia: &str) -> Inventory {' @'
fn total_memory_bytes(meminfo: &str) -> Option<u64> {
    let kib = meminfo.lines().find_map(|line| {
        let (key, value) = line.split_once(':')?;
        if key.trim() != "MemTotal" { return None; }
        value.split_whitespace().next()?.parse::<u64>().ok()
    })?;
    (kib > 0).then(|| kib.checked_mul(1024)).flatten()
}

fn describe(hardware: &mut Hardware, root: &Path, nvidia: &str) -> Inventory {
    hardware.ram_bytes = fs::read_to_string(root.join("proc/meminfo"))
        .ok()
        .and_then(|text| total_memory_bytes(&text));
'@
Replace-RequiredText $linuxHardware 'fn linux_facts_skip_connectors_and_exclude_unrelated_device_fields() {' @'
fn linux_memtotal_is_parsed_in_kib_and_unknown_stays_unknown() {
    assert_eq!(total_memory_bytes("MemTotal:       16384000 kB\nMemFree: 1 kB\n"), Some(16_777_216_000));
    assert_eq!(total_memory_bytes("MemFree: 10 kB\n"), None);
    assert_eq!(total_memory_bytes("MemTotal: unknown kB\n"), None);
}

#[test]
fn linux_facts_skip_connectors_and_exclude_unrelated_device_fields() {
'@

$sharedHardwareSource = Join-Path $root 'launcher\src-tauri\src\hardware.rs'
Replace-RequiredText $sharedHardwareSource '                logical_cores: 8,
                os: "Windows".into(),' @'
                logical_cores: 8,
                ram_bytes: None,
                os: "Windows".into(),
'@

$budgetSource = Join-Path $root 'launcher\src-tauri\src\budget.rs'
Replace-RequiredText $budgetSource '            logical_cores: 8,' @'
            logical_cores: 8,
            ram_bytes: None,
'@

$typesSource = Join-Path $root 'launcher\src\types.ts'
Replace-RequiredText $typesSource '  logicalCores: number\n  os: string' @'
  logicalCores: number
  /** Installed physical RAM; absent if the operating system cannot report it. */
  ramBytes?: number
  os: string
'@


$tauriConfigPath = Join-Path $root 'launcher\src-tauri\tauri.conf.json'
$tauriConfigText = Get-Content -LiteralPath $tauriConfigPath -Raw -Encoding UTF8
$tauriConfigText = $tauriConfigText.Replace('"productName": "Vodka Continued"', '"productName": "ARMY"')
$tauriConfigText = $tauriConfigText.Replace('"title": "Vodka Continued"', '"title": "ARMY"')
$tauriConfigText = $tauriConfigText.Replace('"publisher": "Vodka Continued"', '"publisher": "ARMY"')
Set-Content -LiteralPath $tauriConfigPath -Value $tauriConfigText -Encoding UTF8
$pathsSource = Join-Path $root 'launcher\src-tauri\src\platform\windows\paths.rs'
Replace-RequiredText $pathsSource 'vodka-continued.exe' 'ARMY-CORE.exe'

$configSource = Join-Path $root 'launcher\src-tauri\src\config.rs'
$configText = Get-Content -LiteralPath $configSource -Raw -Encoding UTF8
$configText = $configText.Replace('vodka-continued.exe', 'ARMY-CORE.exe')
$configText = $configText.Replace('vodka-continued-launcher.exe', 'ARMY.exe')
$configText = $configText.Replace('VODKA', 'ARMY')
# Preserve the private build fingerprint contract shared with apps/larp/build.rs.
$configText = $configText.Replace('ARMY_BUILD_ID', 'VODKA_BUILD_ID')
$configText = $configText.Replace('ARMY-BUILD-ID', 'VODKA-BUILD-ID')
Set-Content -LiteralPath $configSource -Value $configText -Encoding UTF8

$runtimeBuildSource = Join-Path $root 'apps\larp\build.rs'
Replace-RequiredText $runtimeBuildSource 'vodka-continued.exe' 'ARMY-CORE.exe'
Replace-RequiredText $runtimeBuildSource 'vodka-continued' 'ARMY-CORE'
Replace-RequiredText $runtimeBuildSource 'VODKA by skuza and contributors' 'ARMY runtime, based on GPL-3.0-or-later components'

# Keep every Rust call site, path migration, test fixture and UI translation in
# agreement with the actual files shipped in the portable archive.
Get-ChildItem -LiteralPath (Join-Path $root 'launcher\src-tauri\src') -Recurse -Filter '*.rs' -File | ForEach-Object {
    $content = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8
    $content = $content.Replace('vodka-continued.exe', 'ARMY-CORE.exe')
    $content = $content.Replace('vodka-continued-launcher.exe', 'ARMY.exe')
    $content = $content.Replace('vodka-native.exe', 'ARMY-NATIVE-FPS.exe')
    Set-Content -LiteralPath $_.FullName -Value $content -Encoding UTF8
}
Get-ChildItem -LiteralPath (Join-Path $root 'launcher\src') -Recurse -Filter '*.ts' -File | ForEach-Object {
    $content = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8
    $content = $content.Replace('vodka-continued.exe', 'ARMY-CORE.exe')
    $content = $content.Replace('vodka-continued-win64.zip', 'ARMY-Windows-x64.zip')
    Set-Content -LiteralPath $_.FullName -Value $content -Encoding UTF8
}

# Rename the runtime package itself, not just the outer launcher archive.
$releaseBuildPath = Join-Path $root 'scripts\build-release.ps1'
$releaseBuildText = Get-Content -LiteralPath $releaseBuildPath -Raw -Encoding UTF8
$releaseBuildText = $releaseBuildText.Replace('vodka-continued.exe', 'ARMY-CORE.exe')
# The upstream launcher is built and fingerprint-checked as
# vodka-continued-launcher.exe. Rename only its packaged copy after validation.
$releaseBuildText = $releaseBuildText.Replace("@('ARMY-CORE.exe', 'vodka-continued-launcher.exe', 'LICENSE'", "@('ARMY-CORE.exe', 'ARMY.exe', 'LICENSE'")
$releaseBuildText = $releaseBuildText.Replace("Copy-Item -LiteralPath $launcherExe -Destination (Join-Path $payload 'vodka-continued-launcher.exe')", "Copy-Item -LiteralPath $launcherExe -Destination (Join-Path $payload 'ARMY.exe')")
$releaseBuildText = $releaseBuildText.Replace("@('vodka-continued.exe', 'vodka-continued-launcher.exe')", "@('ARMY-CORE.exe', 'ARMY.exe')")
$releaseBuildText = $releaseBuildText.Replace("$program = $name -in 'vodka-continued.exe', 'vodka-continued-launcher.exe'", "$program = $name -in 'ARMY-CORE.exe', 'ARMY.exe'")

$releaseBuildText = $releaseBuildText.Replace('vodka-continued-win64', 'army-core-win64')
$releaseBuildText = $releaseBuildText.Replace('Vodka-Continued-Setup.exe', 'ARMY-Setup.exe')
$releaseBuildText = $releaseBuildText.Replace("'^(vodka-native\.exe|", "'^(ARMY-NATIVE-FPS\.exe|")
$releaseBuildText = $releaseBuildText.Replace('Copy-Item -LiteralPath (Join-Path $nativeOut $name) -Destination (Join-Path $payload "native/$name")', '$nativePackageName = if ($name -eq ''vodka-native.exe'') { ''ARMY-NATIVE-FPS.exe'' } else { $name }' + [Environment]::NewLine + '        Copy-Item -LiteralPath (Join-Path $nativeOut $name) -Destination (Join-Path $payload "native/$nativePackageName")')
$releaseBuildText = $releaseBuildText.Replace('@($nativePrograms | ForEach-Object { "native/$_" })', '@($nativePrograms | ForEach-Object { if ($_ -eq ''vodka-native.exe'') { ''native/ARMY-NATIVE-FPS.exe'' } else { "native/$_" } })')
Set-Content -LiteralPath $releaseBuildPath -Value $releaseBuildText -Encoding UTF8

# Profiles use only setting values already supported by the runtime.
$graphicsPath = Join-Path $root 'launcher\src\graphics-presets.ts'
$graphicsText = Get-Content -LiteralPath $graphicsPath -Raw -Encoding UTF8
$graphicsText = $graphicsText.Replace("mode: 'ultra performance'", "mode: 'performance'")
$graphicsText = $graphicsText.Replace("texture: '2 levels down'", "texture: '1 level down'")
$graphicsText = $graphicsText.Replace("hint: 'Emergency low-memory profile: one-third internal resolution and reduced texture residency.'", "hint: 'Lowest VRAM use. Reduced texture detail, draw distance and crowd density.'")
$graphicsText = $graphicsText.Replace("hint: 'Low-memory profile: prioritize frame-time stability and avoid texture streaming spikes.'", "hint: 'Lightweight profile for 6 GB graphics cards.'")
$graphicsText = $graphicsText.Replace("hint: '30 FPS target profile for 8 GB GPUs: DLSS/FSR Performance, reduced texture pressure and crowd load.'", "hint: 'Balanced image quality and memory use for 8 GB graphics cards.'")
Set-Content -LiteralPath $graphicsPath -Value $graphicsText -Encoding UTF8

# Advanced profile validation is performed after the generated profile source is injected.


$platformMetadataPath = Join-Path $root 'launcher\src-tauri\src\platform\mod.rs'
$platformMetadata = Get-Content -LiteralPath $platformMetadataPath -Raw -Encoding UTF8
$platformMetadata = $platformMetadata.Replace('vodka-continued-win64.zip', 'ARMY-Windows-x64.zip')
Set-Content -LiteralPath $platformMetadataPath -Value $platformMetadata -Encoding UTF8


$changeLogPath = Join-Path $root 'CHANGELOG.md'
$changeLogText = Get-Content -LiteralPath $changeLogPath -Raw -Encoding UTF8
$changeLogText = $changeLogText.Replace('Vodka Continued', 'ARMY')
$changeLogText = $changeLogText.Replace('VODKA', 'ARMY')
$changeLogText = $changeLogText.Replace('vodka-continued', 'army-core')
$changeLogText = $changeLogText.Replace('vodka-native.exe', 'ARMY-NATIVE-FPS.exe')
Set-Content -LiteralPath $changeLogPath -Value $changeLogText -Encoding UTF8
$nativeReadmePath = Join-Path $root 'native\README.md'
$nativeReadmeText = Get-Content -LiteralPath $nativeReadmePath -Raw -Encoding UTF8
$nativeReadmeText = $nativeReadmeText.Replace('vodka-continued.exe', 'ARMY-CORE.exe')
$nativeReadmeText = $nativeReadmeText.Replace('vodka-native.exe', 'ARMY-NATIVE-FPS.exe')
$nativeReadmeText = $nativeReadmeText.Replace('VODKA', 'ARMY')
$nativeReadmeText = $nativeReadmeText.Replace('Vodka Continued', 'ARMY')
$nativeReadmeText = $nativeReadmeText.Replace('vodka-continued', 'army-core')
Set-Content -LiteralPath $nativeReadmePath -Value $nativeReadmeText -Encoding UTF8



# ARMY: real VRAM budgets and Cyrillic fallback.
# The overlay's Outfit + Noto Sans SC fonts do not cover Cyrillic; use the
# SIL Open Font License Noto Sans fallback for Russian glyphs.
$armyCyrillicFont = Join-Path $root 'crates\larp-overlay\assets\NotoSans-Regular.ttf'
$armyCyrillicLicense = Join-Path $root 'crates\larp-overlay\assets\FONT-OFL-NotoSans.txt'
Invoke-WebRequest -Uri 'https://raw.githubusercontent.com/google/fonts/main/ofl/notosans/NotoSans%5Bwdth,wght%5D.ttf' -OutFile $armyCyrillicFont -TimeoutSec 90
Invoke-WebRequest -Uri 'https://raw.githubusercontent.com/google/fonts/main/ofl/notosans/OFL.txt' -OutFile $armyCyrillicLicense -TimeoutSec 90
if ((Get-Item -LiteralPath $armyCyrillicFont).Length -lt 100000 -or (Get-Item -LiteralPath $armyCyrillicLicense).Length -lt 1000) {
    throw 'The Noto Sans Cyrillic font or its OFL license download is incomplete.'
}

$overlayTextPath = Join-Path $root 'crates\larp-overlay\src\text.rs'
$overlayText = Get-Content -LiteralPath $overlayTextPath -Raw -Encoding UTF8
$nl = [Environment]::NewLine

# Replace the CJK font declaration by position so CRLF/LF checkout settings
# cannot make this source patch silently miss.
$fontStart = $overlayText.IndexOf('pub(super) fn cjk_font()')
$fontEnd = $overlayText.IndexOf('fn glyph_of(', $fontStart)
if ($fontStart -lt 0 -or $fontEnd -lt $fontStart) { throw 'Could not locate overlay font declarations.' }
$newFonts = @'
pub(super) fn cjk_font() -> &'static FontRef<'static> {
    static FONT: LazyLock<FontRef<'static>> = LazyLock::new(|| {
        FontRef::try_from_slice(include_bytes!("../assets/NotoSansSC.ttf")).expect("embedded CJK font")
    });
    &FONT
}

/// Noto Sans with Cyrillic glyphs, embedded under the SIL Open Font License.
pub(super) fn cyrillic_font() -> &'static FontRef<'static> {
    static FONT: LazyLock<FontRef<'static>> = LazyLock::new(|| {
        FontRef::try_from_slice(include_bytes!("../assets/NotoSans-Regular.ttf")).expect("embedded Cyrillic font")
    });
    &FONT
}

'@
$overlayText = $overlayText.Substring(0, $fontStart) + $newFonts + $overlayText.Substring($fontEnd)

# Add the Cyrillic font to Pen and use a three-way fallback selector.
$penStart = $overlayText.IndexOf('struct Pen {')
$penEnd = $overlayText.IndexOf('}', $penStart)
if ($penStart -lt 0 -or $penEnd -lt $penStart) { throw 'Could not locate overlay Pen structure.' }
$penStruct = $overlayText.Substring($penStart, $penEnd - $penStart + 1)
if (-not $penStruct.Contains("cjk: &'static FontRef<'static>,")) { throw 'Overlay Pen CJK field was not found.' }
$penStruct = $penStruct.Replace("cjk: &'static FontRef<'static>,", "cjk: &'static FontRef<'static>," + $nl + "    cyrillic: &'static FontRef<'static>,")
$penStruct = $penStruct.Replace('previous: Option<(bool, GlyphId)>', 'previous: Option<(u8, GlyphId)>')
$overlayText = $overlayText.Substring(0, $penStart) + $penStruct + $overlayText.Substring($penEnd + 1)
$overlayText = $overlayText.Replace('            cjk: cjk_font(),', '            cjk: cjk_font(),' + $nl + '            cyrillic: cyrillic_font(),')

$pushStart = $overlayText.IndexOf('    fn push(&mut self, c: char)')
if ($pushStart -lt 0) { throw 'Could not locate overlay glyph push function.' }
$pushBrace = $overlayText.IndexOf('{', $pushStart)
if ($pushBrace -lt 0) { throw 'Could not locate overlay glyph push body.' }
$pushDepth = 0
$pushEnd = -1
for ($i = $pushBrace; $i -lt $overlayText.Length; $i++) {
    if ($overlayText[$i] -eq '{') { $pushDepth++ }
    elseif ($overlayText[$i] -eq '}') {
        $pushDepth--
        if ($pushDepth -eq 0) { $pushEnd = $i + 1; break }
    }
}
if ($pushEnd -lt 0) { throw 'Could not find the end of overlay glyph push function.' }
$newPush = @'
    fn push(&mut self, c: char) -> (GlyphId, u8, f32) {
        // 0: Outfit, 1: Noto Sans SC, 2: Noto Sans Cyrillic.
        let (id, fallback) = if c.is_ascii_digit() {
            (self.weight.digits[usize::from(c as u8 - b'0')], 0)
        } else if let Some(id) = glyph_of(&self.weight.font, c) {
            (id, 0)
        } else if let Some(id) = glyph_of(self.cjk, c) {
            (id, 1)
        } else if let Some(id) = glyph_of(self.cyrillic, c) {
            (id, 2)
        } else {
            (self.weight.glyph(c), 0)
        };
        if let Some((previous_fallback, previous)) = self.previous.replace((fallback, id)) {
            if fallback == 0 && previous_fallback == 0 {
                self.advance += self.weight.kern.get(&(previous, id)).unwrap_or(&0.0) + self.tracking;
            }
        }
        let x = self.width();
        self.advance += match fallback {
            1 => self.cjk.h_advance_unscaled(id),
            2 => self.cyrillic.h_advance_unscaled(id),
            _ => self.weight.font.h_advance_unscaled(id),
        };
        (id, fallback, x)
    }
'@
$overlayText = $overlayText.Substring(0, $pushStart) + $newPush + $overlayText.Substring($pushEnd)

$overlayText = $overlayText.Replace('let font = if key.cjk { cjk_font() } else { &key.face.weight().font };', 'let font = match key.fallback { 1 => cjk_font(), 2 => cyrillic_font(), _ => &key.face.weight().font };')
$keyStart = $overlayText.IndexOf('struct Key {')
$keyEnd = $overlayText.IndexOf('}', $keyStart)
if ($keyStart -lt 0 -or $keyEnd -lt $keyStart) { throw 'Could not locate overlay glyph cache key.' }
$keyStruct = $overlayText.Substring($keyStart, $keyEnd - $keyStart + 1)
if (-not $keyStruct.Contains('cjk: bool,')) { throw 'Overlay glyph cache CJK selector was not found.' }
$keyStruct = $keyStruct.Replace('cjk: bool,', 'fallback: u8,')
$overlayText = $overlayText.Substring(0, $keyStart) + $keyStruct + $overlayText.Substring($keyEnd + 1)
$overlayText = $overlayText.Replace('let (glyph, cjk, offset) = pen.push(c);', 'let (glyph, fallback, offset) = pen.push(c);')
$overlayText = $overlayText.Replace('                cjk,', '                fallback,')
if ($overlayText.Contains('key.cjk') -or $overlayText.Contains('cjk: bool') -or $overlayText.Contains('(GlyphId, bool, f32)')) {
    throw 'Cyrillic font integration left an obsolete boolean glyph selector in text.rs.'
}

# Test every Russian Cyrillic letter so missing glyphs cannot regress.
$testFunction = $overlayText.IndexOf('fn numbers_stay_put_and_letters_kern()')
$testStart = $overlayText.LastIndexOf('    #[test]', $testFunction)
if ($testFunction -lt 0 -or $testStart -lt 0) { throw 'Could not locate overlay text unit test insertion point.' }
$newTest = @'
    #[test]
    fn russian_cyrillic_glyphs_are_embedded_and_measurable() {
        for character in "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя".chars() {
            assert!(glyph_of(cyrillic_font(), character).is_some(), "missing glyph {character}");
        }
        assert!(measure("Память видеокарты", BODY) > 0.0);
    }

'@
$overlayText = $overlayText.Substring(0, $testStart) + $newTest + $overlayText.Substring($testStart)
if (-not $overlayText.Contains('include_bytes!("../assets/NotoSans-Regular.ttf")') -or -not $overlayText.Contains('self.cyrillic.h_advance_unscaled(id)')) {
    throw 'Cyrillic font integration did not apply completely.'
}
Set-Content -LiteralPath $overlayTextPath -Value $overlayText -Encoding UTF8

# ARMY frame-time diagnostics: report frames slower than 16 ms and include
# the detailed submission breakdown. This is measurement only; it does not
# change frame pacing or wait budgets. It helps identify texture/PSO/GPU stalls.
$environmentPath = Join-Path $root 'launcher\src-tauri\src\process\environment.rs'
$environment = Get-Content -LiteralPath $environmentPath -Raw -Encoding UTF8
$environmentAnchor = '    child.env("LARP_LOG", "info").env("NO_COLOR", "1");'
$environmentPatch = @'
    child.env("LARP_LOG", "info").env("NO_COLOR", "1");
    if kind == Kind::Play {
        child.env("LARP_HITCH_MS", "33");
        child.env("LARP_LOG_HITCH_DETAIL", "1");
    }
'@
if ([regex]::Matches($environment, [regex]::Escape($environmentAnchor)).Count -ne 1) {
    throw 'Could not uniquely locate runtime launch environment for ARMY hitch diagnostics.'
}
$environment = $environment.Replace($environmentAnchor, $environmentPatch.TrimEnd())
Set-Content -LiteralPath $environmentPath -Value $environment -Encoding UTF8

# Report actual streamed-memory allocation refusals in Release logs, but only
# when the cumulative count changes. This makes texture starvation diagnosable
# without per-frame log spam or changing allocator policy.
$pagerSource = Join-Path $root 'crates\larp-gpu\src\pager.rs'
Replace-RequiredText $pagerSource '    let (textures, texture_bytes, texture_pages) = crate::texevents::placed_in(base as u64, size as u64);
    tracing::debug!(' @'
    let (textures, texture_bytes, texture_pages) = crate::texevents::placed_in(base as u64, size as u64);
    static REPORTED_REFUSALS: AtomicU64 = AtomicU64::new(0);
    let refused_budget = REFUSED_FOR_BUDGET.load(Relaxed);
    let refused_space = REFUSED_FOR_SPACE.load(Relaxed);
    let refusals = refused_budget.saturating_add(refused_space);
    let previously_reported = REPORTED_REFUSALS.swap(refusals, Relaxed);
    if refusals > previously_reported {
        tracing::warn!(
            "streamed memory allocation refusals since launch: budget {refused_budget}, arena space {refused_space}; pool use {:.1} MB / {:.1} MB",
            mb(used),
            mb(budget),
        );
    }
    tracing::debug!(
'@

# Keep the upstream 192 MiB decoded DirectStorage working set on 16–23 GiB
# systems. On 16 GiB machines, spare RAM is valuable for the game and Windows;
# the cache already releases decoded blocks when memory pressure is signalled.
$inflateCachePath = Join-Path $root 'crates\larp-hle\src\modules\dstorage\inflate_cache.rs'
$inflateCache = Get-Content -LiteralPath $inflateCachePath -Raw -Encoding UTF8
$oldInflateBudget = '        Some(15..) => 192,'
$newInflateBudget = '        Some(15..) => 192,'
if ([regex]::Matches($inflateCache, [regex]::Escape($oldInflateBudget)).Count -ne 1) {
    throw 'Could not uniquely locate the 16 GiB DirectStorage decoded-cache budget.'
}
$inflateCache = $inflateCache.Replace($oldInflateBudget, $newInflateBudget)
Set-Content -LiteralPath $inflateCachePath -Value $inflateCache -Encoding UTF8

# Each visible VRAM tier now sets the runtime's actual --card-budget and
# --stream-budget arguments, plus real game texture/LOD/density controls.
$armyProfiles = @'
const detailedGraphics = (quality: string, extra: Values): Values => ({
  directional_shadow_quality: quality,
  global_illumination_quality: quality,
  lighting_quality: quality,
  local_shadow_quality: quality,
  mirror_quality: quality,
  particle_quality: quality,
  reflection_quality: quality,
  subsurface_scatter_quality: quality,
  tessellation: quality,
  texture_quality: quality,
  volumetrics_quality: quality,
  water_quality: quality,
  alpha_transmission: quality,
  bvh_quality: quality,
  decal_quality: quality,
  deepsurface_quality: quality,
  fur_display_quality: quality,
  hair_gpu_memory_budget: quality,
  hair_simulation_quality: quality,
  texture_streaming_quality: quality,
  ped_max_texture_quality: quality,
  ped_prop_max_texture_quality: quality,
  vehicle_max_texture_quality: quality,
  weapon_max_texture_quality: quality,
  pom_quality: quality,
  shadow_alpha_shadow_quality: quality,
  shadow_grass_shadows: quality,
  volumetrics_lighting_quality: quality,
  water_lighting_quality: quality,
  water_simulation_quality: quality,
  water_surface_wave_sim_quality: quality,
  timecycle_quality: quality,
  ...extra,
})

const profiles = [
  {
    id: 'vram-4', label: '4 GB VRAM', mode: 'ultra performance',
    draw: '40%', lod: '0.5', density: '25%', texture: '2 levels down',
    cardBudgetMb: 4096, streamBudgetMb: 2048,
    overrides: detailedGraphics('low', {
      frame_rate: '30', frame_pacing: 'on', upscaler_sharpening: '0.3',
      texture_sharpness: 'soft', anisotropic_filtering: 'on',
      ray_reconstruction: 'off', raw_reflections: 'off', full_reflections: 'off',
      frame_generation: 'off', reflex: 'on', anti_lag: 'on',
      rt_directional_shadows: 'low', rt_lod_light_shadows: 'off', rt_dynamic_shadows: 'off',
      water_reflection_res_x: '256', water_reflection_res_y: '128', water_reflection_ssr: 'off',
      decoration_resolution_shift: '3', directional_screen_space_shadow_quality: '0',
      grass_lod: '0.5', small_cull_threshold: '2', lod_scale: '0.5',
      vehicle_hd_count: '0', damage_models_enabled: 'on', async_compute_enabled: 'on',
      tree_tessellation_enabled: 'off', volumetrics_raymarch_resolution_unclamped: 'off',
      map_msaa: 'off', vrs_enabled: 'off',
      depth_of_field: 'off', vignette: 'off', aim_vignette: 'off',
      dark_edges: 'off', heat_haze: 'off',
    }),
    hint: '4 GB: aggressive low-memory graphics, 30 FPS cap, with a 2 GB streaming pool to reduce texture starvation.',
  },
  {
    id: 'vram-6', label: '6 GB VRAM', mode: 'performance',
    draw: '55%', lod: '0.75', density: '40%', texture: '2 levels down',
    cardBudgetMb: 6144, streamBudgetMb: 3072,
    overrides: detailedGraphics('low', {
      frame_rate: '30', frame_pacing: 'on', upscaler_sharpening: '0.4',
      texture_sharpness: 'soft', anisotropic_filtering: 'on',
      ray_reconstruction: 'off', raw_reflections: 'off', full_reflections: 'off',
      frame_generation: 'off', reflex: 'on', anti_lag: 'on',
      rt_directional_shadows: 'low', rt_lod_light_shadows: 'off', rt_dynamic_shadows: 'off',
      water_reflection_res_x: '384', water_reflection_res_y: '192', water_reflection_ssr: 'off',
      decoration_resolution_shift: '3', directional_screen_space_shadow_quality: '0',
      grass_lod: '0.75', small_cull_threshold: '1', lod_scale: '0.75',
      vehicle_hd_count: '0', damage_models_enabled: 'on', async_compute_enabled: 'on',
      tree_tessellation_enabled: 'off', volumetrics_raymarch_resolution_unclamped: 'off',
      map_msaa: 'off', vrs_enabled: 'off',
      depth_of_field: 'off', vignette: 'off', aim_vignette: 'off',
      dark_edges: 'off', heat_haze: 'off',
    }),
    hint: '6 GB: low/medium mix with a 3 GB streaming pool, restrained shadows and reflections; 30 FPS cap.',
  },
  {
    id: 'vram-8', label: '8 GB VRAM', mode: 'performance',
    draw: '65%', lod: '0.75', density: '40%', texture: '1 level down',
    cardBudgetMb: 8192, streamBudgetMb: 3584,
    overrides: detailedGraphics('medium', {
      // Keep the 8 GB tier's costly GPU passes conservative while retaining medium base detail.
      directional_shadow_quality: 'low', lighting_quality: 'low',
      global_illumination_quality: 'low', local_shadow_quality: 'low', mirror_quality: 'low',
      particle_quality: 'low', reflection_quality: 'low', subsurface_scatter_quality: 'low',
      tessellation: 'low', decal_quality: 'low', pom_quality: 'low', shadow_grass_shadows: 'low',
      volumetrics_quality: 'low',
      water_quality: 'low', bvh_quality: 'low', deepsurface_quality: 'low',
      water_reflection_res_x: '512', water_reflection_res_y: '256', water_reflection_ssr: 'off',
      volumetrics_lighting_quality: 'low', water_lighting_quality: 'low',
      water_simulation_quality: 'low', water_surface_wave_sim_quality: 'low',
      frame_rate: '30', frame_pacing: 'on', upscaler_sharpening: '0.5',
      texture_sharpness: 'sharp', anisotropic_filtering: 'on',
      ray_reconstruction: 'off', raw_reflections: 'off', full_reflections: 'off',
      frame_generation: 'off', reflex: 'on', anti_lag: 'on',
      rt_directional_shadows: 'low', rt_lod_light_shadows: 'off', rt_dynamic_shadows: 'off',
      decoration_resolution_shift: '1', directional_screen_space_shadow_quality: '1',
      grass_lod: '0.75', small_cull_threshold: '1', lod_scale: '0.75',
      vehicle_hd_count: '0', damage_models_enabled: 'on', async_compute_enabled: 'on',
      tree_tessellation_enabled: 'off', volumetrics_raymarch_resolution_unclamped: 'off',
      map_msaa: 'off', vrs_enabled: 'off',
      depth_of_field: 'on', vignette: 'on', aim_vignette: 'on',
      dark_edges: 'on', heat_haze: 'off',
    }),
    hint: '8 GB: medium base detail, reduced GPU-heavy effects and scene density, a conservative 3.5 GiB streaming pool and a 30 FPS cap.',
  },
  {
    id: 'vram-12', label: '12+ GB VRAM', mode: 'quality',
    draw: '90%', lod: '1', density: '65%', texture: 'full',
    cardBudgetMb: 12288, streamBudgetMb: 6144,
    overrides: detailedGraphics('high', {
      frame_rate: '60', frame_pacing: 'on', upscaler_sharpening: '0.6',
      texture_sharpness: 'sharp', anisotropic_filtering: 'on',
      ray_reconstruction: 'off', raw_reflections: 'off', full_reflections: 'on',
      frame_generation: 'off', reflex: 'on', anti_lag: 'on',
      rt_directional_shadows: 'medium', rt_lod_light_shadows: 'off', rt_dynamic_shadows: 'off',
      water_reflection_res_x: '1024', water_reflection_res_y: '512', water_reflection_ssr: 'on',
      decoration_resolution_shift: '0', directional_screen_space_shadow_quality: '2',
      grass_lod: '1.5', small_cull_threshold: '0', lod_scale: '1',
      vehicle_hd_count: '1', damage_models_enabled: 'on', async_compute_enabled: 'on',
      tree_tessellation_enabled: 'off', volumetrics_raymarch_resolution_unclamped: 'on',
      map_msaa: 'off', vrs_enabled: 'off',
      depth_of_field: 'on', vignette: 'on', aim_vignette: 'on',
      dark_edges: 'on', heat_haze: 'on',
    }),
    hint: '12+ GB: high-detail preset with full textures and LOD, but bounded crowd, shadow and reflection costs for steadier frame times.',
  },
]
'@
# Fail the build if an ARMY graphics profile references a setting the pinned
# game schema does not expose. Unknown keys would otherwise be rejected at save time.
$titleSettingsPath = Join-Path $root 'crates/larp-game/src/settings.rs'
$titleSettings = Get-Content -LiteralPath $titleSettingsPath -Raw -Encoding UTF8
$profileSettingKeys = [regex]::Matches($armyProfiles, "(?m)^[ ]{2}([a-z][a-z0-9_]+): quality,|^[ ]{6}([a-z][a-z0-9_]+): '[^']+'")
$missingProfileKeys = @(
    foreach ($match in $profileSettingKeys) {
        $key = if ($match.Groups[1].Success) { $match.Groups[1].Value } else { $match.Groups[2].Value }
        if (-not $titleSettings.Contains('"' + $key + '"')) { $key }
    }
) | Sort-Object -Unique
if ($missingProfileKeys.Count -gt 0) {
    throw "ARMY graphics profiles contain unsupported game settings: $($missingProfileKeys -join ', ')"
}

$profileStart = $graphics.IndexOf('const profiles = [')
$profileMarker = $graphics.IndexOf('// Detail overrides adapted', $profileStart)
$profileEnd = $graphics.LastIndexOf(']', $profileMarker)
if ($profileStart -lt 0 -or $profileMarker -lt 0 -or $profileEnd -lt $profileStart) { throw 'Could not locate the ARMY VRAM profile definitions.' }
$graphics = $graphics.Substring(0, $profileStart) + $armyProfiles + [Environment]::NewLine + [Environment]::NewLine + $graphics.Substring($profileEnd + 1)

$builderStart = $graphics.IndexOf('export function graphicsPresets()')
$builderEnd = $graphics.IndexOf('export function matchesPreset(', $builderStart)
if ($builderStart -lt 0 -or $builderEnd -lt $builderStart) { throw 'Could not locate graphicsPresets and matchesPreset functions.' }
$newBuilder = @'
export function graphicsPresets() {
  const nvidia = isNvidiaGpu()
  const pins = presetOverrides()
  return profiles.map(profile => {
    const { cardBudgetMb, streamBudgetMb, overrides, ...visible } = profile
    const settings: Values = {
      upscaler: nvidia ? 'dlss' : 'fsr', upscaler_mode: profile.mode,
      texture_detail: profile.texture, draw_scale: profile.draw, lod_scale: profile.lod,
      crowd_density: profile.density, traffic_density: profile.density,
      ...overrides,
    }
    for (const key of pins) delete settings[key]
    return {
      ...visible,
      launch: { cardBudget: cardBudgetMb, streamBudget: streamBudgetMb },
      settings,
    }
  })
}

'@
$graphics = $graphics.Substring(0, $builderStart) + $newBuilder + $graphics.Substring($builderEnd)

$matchesStart = $graphics.IndexOf('export function matchesPreset(')
$matchesEnd = $graphics.IndexOf('export function recommendedTier(', $matchesStart)
if ($matchesStart -lt 0 -or $matchesEnd -lt $matchesStart) { throw 'Could not locate graphics profile matching function.' }
$newMatches = @'
export function matchesPreset({ launch, settings }: GraphicsPreset): boolean {
  return !state.hardwarePending &&
    Object.entries(launch).every(([key, value]) => state.config.launch[key as keyof LaunchOptions] === value) &&
    Object.entries(settings).every(([key, value]) => settingValue(key) === value)
}

'@
$graphics = $graphics.Substring(0, $matchesStart) + $newMatches + $graphics.Substring($matchesEnd)

# The upstream recommendation still points at the removed generic "performance"
# tier. Keep it aligned with the actual ARMY VRAM profile IDs and thresholds.
$recommendStart = $graphics.IndexOf('export function recommendedTier()')
$recommendEnd = $graphics.IndexOf('export function applyPreset(', $recommendStart)
if ($recommendStart -lt 0 -or $recommendEnd -lt $recommendStart) { throw 'Could not locate graphics tier recommendation functions.' }
$newRecommendation = @'
export function recommendedTier(): { id: string, why: string } | undefined {
  const bytes = state.hardware?.vramBytes
  const threads = state.hardware?.logicalCores
  const ramBytes = state.hardware?.ramBytes
  let tier: 'vram-4' | 'vram-6' | 'vram-8' | 'vram-12' | undefined
  let reason = ''

  if (bytes != null && bytes > 0) {
    const gib = bytes / 2 ** 30
    if (gib < 5) {
      tier = 'vram-4'
      reason = 'Recommended for GPUs with 4 GB VRAM'
    } else if (gib < 7) {
      tier = 'vram-6'
      reason = 'Recommended for GPUs with 6 GB VRAM'
    } else if (gib < 11.5) {
      tier = 'vram-8'
      reason = 'Recommended for GPUs with 8–10 GB VRAM'
    } else {
      tier = 'vram-12'
      reason = 'Recommended for GPUs with 12 GB or more VRAM'
    }
  } else if (threads != null && threads > 0) {
    tier = threads <= 4 ? 'vram-4' : threads <= 8 ? 'vram-6' : 'vram-8'
    reason = 'Conservative graphics tier recommended because dedicated VRAM data is unavailable'
  }

  if (!tier) return undefined

  if (threads != null && threads > 0) {
    if (threads <= 4 && tier !== 'vram-4') {
      tier = 'vram-4'
      reason += ' (capped for a CPU with 4 or fewer logical threads)'
    } else if (threads <= 8 && (tier === 'vram-8' || tier === 'vram-12')) {
      tier = 'vram-6'
      reason += ' (capped for a CPU with 8 or fewer logical threads)'
    }
  }

  // RAM caps are deliberately conservative and affect only clean first-run setup.
  if (ramBytes != null && ramBytes > 0) {
    const ramGiB = ramBytes / 2 ** 30
    if (ramGiB < 10 && tier !== 'vram-4') {
      tier = 'vram-4'
      reason += ' (capped for systems with less than 10 GB RAM)'
    } else if (ramGiB < 14 && (tier === 'vram-8' || tier === 'vram-12')) {
      tier = 'vram-6'
      reason += ' (capped for systems with less than 14 GB RAM)'
    } else if (ramGiB < 22 && tier === 'vram-12') {
      tier = 'vram-8'
      reason += ' (capped for systems with less than 22 GB RAM)'
    }
  }
  return { id: tier, why: reason }
}

export function needsMoreVram(id: string): boolean {
  const bytes = state.hardware?.vramBytes
  return (id === 'ps5-pro' || id === 'vram-12') &&
    bytes != null && bytes > 0 && bytes < 11.5 * 2 ** 30
}

'@
$graphics = $graphics.Substring(0, $recommendStart) + $newRecommendation + $graphics.Substring($recommendEnd)

$customStart = $graphics.IndexOf('export function customPreset(): GraphicsPreset | undefined {')
$customEnd = $graphics.IndexOf('export function applyWithUndo(', $customStart)
if ($customStart -lt 0 -or $customEnd -lt $customStart) { throw 'Could not locate custom preset restoration function.' }
$newCustom = @'
export function customPreset(): GraphicsPreset | undefined {
  const key = mixKey()
  try {
    const saved = JSON.parse(sessionMixes.get(key) ?? localStorage.getItem(key) ?? 'null')
    if (!saved?.settings) return
    // Only restore keys still owned by a tier, excluding current Linux pins.
    const settings: Values = {}
    const pins: string[] = presetOverrides()
    const earlier = ['frame_generator', 'frame_generation'].filter(name => Object.hasOwn(saved.settings, name) && !pins.includes(name))
    for (const name of [...Object.keys(graphicsPresets()[0].settings), ...earlier]) {
      if (!Object.hasOwn(saved.settings, name) && ['upscaler', 'upscaler_mode'].includes(name)) continue
      const value = saved.settings[name]
      if (typeof value !== 'string' || !value || /[\r\n\0]/.test(value)) return
      settings[name] = value
    }
    const launch: Partial<LaunchOptions> = {}
    const savedLaunch = saved.launch && typeof saved.launch === 'object' ? saved.launch : {}
    for (const name of ['cardBudget', 'streamBudget'] as const) {
      if (!Object.hasOwn(savedLaunch, name)) continue
      const value = savedLaunch[name]
      if (value === null || (typeof value === 'number' && Number.isSafeInteger(value) && value >= 512 && value <= 131072)) {
        launch[name] = value
      } else {
        return
      }
    }
    const unlocker = savedLaunch.useMfgUnlocker
    if (typeof unlocker === 'boolean') launch.useMfgUnlocker = unlocker
    return { launch, settings }
  } catch {
    return undefined
  }
}

'@
$graphics = $graphics.Substring(0, $customStart) + $newCustom + $graphics.Substring($customEnd)
Set-Content -LiteralPath $graphicsPath -Value $graphics -Encoding UTF8

# Add accurate Russian descriptions for the real VRAM budgets.
$ruPath = Join-Path $root 'launcher\src\locales\ru.ts'
$ru = Get-Content -LiteralPath $ruPath -Raw -Encoding UTF8
$ruAdditions = @'
  "4 GB hard VRAM target. The runtime trims GPU caches, moves eligible resources to system memory and lowers streamed texture budgets.": "Жёсткая цель 4 ГБ видеопамяти. Runtime очищает GPU-кэши, переносит подходящие ресурсы в оперативную память и снижает бюджеты потоковых текстур.",
  "6 GB hard VRAM target with reduced texture residency, streaming pressure and object detail.": "Жёсткая цель 6 ГБ видеопамяти со сниженным объёмом текстур, нагрузкой потоковой загрузки и детализацией объектов.",
  "8 GB hard VRAM target. Balanced performance settings aim to reduce spikes; actual FPS depends on the full PC and game scene.": "Жёсткая цель 8 ГБ видеопамяти. Сбалансированные настройки снижают скачки нагрузки; реальный FPS зависит от всего ПК и игровой сцены.",
  "12 GB target with higher texture detail and larger streaming budgets.": "Цель 12 ГБ с повышенной детализацией текстур и увеличенными бюджетами потоковой загрузки.",
  "Recommended for GPUs with 4 GB VRAM": "Рекомендуется для видеокарт с 4 ГБ видеопамяти",
  "Recommended for GPUs with 6 GB VRAM": "Рекомендуется для видеокарт с 6 ГБ видеопамяти",
  "Recommended for GPUs with 8–10 GB VRAM": "Рекомендуется для видеокарт с 8–10 ГБ видеопамяти",
  "Recommended for GPUs with 12 GB or more VRAM": "Рекомендуется для видеокарт с 12 ГБ видеопамяти и выше",
  "Conservative graphics tier recommended for this CPU": "Для этого процессора рекомендуется более щадящий профиль графики",
'@
$ru = $ru.Replace('  "Simple": "Простая",', $ruAdditions + '  "Simple": "Простая",')
Set-Content -LiteralPath $ruPath -Value $ru -Encoding UTF8

# Regenerate the overlay dictionary after adding the ARMY profile descriptions.
$ruEntries = [System.Collections.Generic.List[string]]::new()
foreach ($line in Get-Content -LiteralPath $ruPath -Encoding UTF8) {
    if ($line -match '^\s*"((?:[^"\\]|\\.)*)"\s*:\s*"((?:[^"\\]|\\.)*)",?\s*$') {
        $sourceText = [regex]::Unescape($Matches[1])
        $translatedText = [regex]::Unescape($Matches[2])
        if ($sourceText -and $translatedText -and -not $sourceText.Contains([char]9) -and -not $translatedText.Contains([char]9)) {
            $ruEntries.Add($sourceText + [char]9 + $translatedText)
        }
    }
}
if ($ruEntries.Count -lt 100) { throw "Russian overlay catalog regeneration returned too few entries: $($ruEntries.Count)." }
$ruEntries | Set-Content -LiteralPath (Join-Path $root 'crates\larp-overlay\assets\ru.tsv') -Encoding UTF8

# Ship the Noto Sans Open Font License with the runtime's third-party notices.
$thirdPartyPath = Join-Path $root 'native\THIRD-PARTY-LICENSES.txt'
$thirdParty = Get-Content -LiteralPath $thirdPartyPath -Raw -Encoding UTF8
if (-not $thirdParty.Contains('Noto Sans')) {
    $thirdParty += [Environment]::NewLine + [Environment]::NewLine + 'Noto Sans — Google Fonts contributors; SIL Open Font License 1.1.' + [Environment]::NewLine
    $thirdParty += Get-Content -LiteralPath $armyCyrillicLicense -Raw -Encoding UTF8
    Set-Content -LiteralPath $thirdPartyPath -Value $thirdParty -Encoding UTF8
}

Write-Host 'ARMY now embeds Cyrillic overlay glyphs and applies real 4/6/8/12 GB runtime memory budgets.'
Write-Host 'ARMY core and renderer filenames, launcher paths, translations and GPU profiles synchronized.'
Write-Host 'ARMY splash branding and 4/6/8/12+ GB VRAM profiles applied.'
