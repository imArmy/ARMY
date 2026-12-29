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

Write-Host 'ARMY branding applied to launcher metadata, shell header, localized visible brand strings and launcher icon.'
