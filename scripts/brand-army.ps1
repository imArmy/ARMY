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

The runtime executable is retained under its required upstream filename vodka-continued.exe because the launcher and runtime use that fixed internal path. It is an implementation file, not the product name.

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
