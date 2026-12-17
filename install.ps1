# Installs EzFlow Column End Offset for the current user and adds it to the Tools menu of ETABS 21 (no admin needed).
# Close ETABS first: it rewrites its settings when it exits.
# .\install.ps1            install or update
# .\install.ps1 -Uninstall remove
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'

$name   = 'EzFlowEtabs'
$menu   = 'EzFlow Column End Offset'
$target = Join-Path $env:LOCALAPPDATA 'Programs\EzFlow\ETABS Column End Offset'
$settings = Join-Path $env:LOCALAPPDATA 'Computers and Structures\ETABS 21\ETABSv21.settings'
$ini    = Join-Path $env:LOCALAPPDATA 'Computers and Structures\ETABS 21\ETABS.ini'

if (Get-Process -Name ETABS -ErrorAction SilentlyContinue) { Write-Host 'Close ETABS first, then run this again.' -ForegroundColor Red; exit 1 }

if ($Uninstall) { Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue }
else {
    $dll = @("$PSScriptRoot\dist\$name.dll", "$PSScriptRoot\$name.dll") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $dll) { Write-Host "$name.dll not found. Extract the whole zip first (or run build.ps1)." -ForegroundColor Red; exit 1 }
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item $dll $target -Force
    Unblock-File (Join-Path $target "$name.dll")     # files copied from another PC may be blocked
}
$path = Join-Path $target "$name.dll"

# ETABS keeps its plugin list in ETABSv21.settings. Once that list exists, plugins written to ETABS.ini can be
# dropped without being picked up, so write to the list directly and use ETABS.ini only when there is no list yet.
$inSettings = $false
if (Test-Path $settings) {
    $doc = New-Object Xml.XmlDocument; $doc.PreserveWhitespace = $true; $doc.Load($settings)
    $node = $doc.SelectSingleNode('/Settings/PlugIn')
    if ($node -and $node.InnerText.Contains('<ArrayOfString')) {
        $list = New-Object Xml.XmlDocument; $list.PreserveWhitespace = $true; $list.LoadXml($node.InnerText)
        foreach ($s in @($list.DocumentElement.ChildNodes)) { if ($s.InnerText -like "*<m_name>$name</m_name>*") { [void]$list.DocumentElement.RemoveChild($s) } }
        if (-not $Uninstall) {
            $s = $list.CreateElement('string')
            $s.InnerText = [string][char]0xFEFF + '<?xml version="1.0" encoding="utf-8"?><PlugIn><ClassID>S_PlugIn</ClassID><ClassVersion>1</ClassVersion>' +
                "<m_name>$name</m_name><m_Path>$([Security.SecurityElement]::Escape($path))</m_Path><m_Text>$menu</m_Text>" +
                '<m_found>true</m_found><m_Info /><m_Hide>false</m_Hide></PlugIn>'
            [void]$list.DocumentElement.AppendChild($s)
        }
        $node.InnerText = $list.OuterXml
        Copy-Item $settings "$settings.ezflow-backup" -Force
        $doc.Save($settings)
        $inSettings = $true
    }
}

if ($inSettings -and -not (Test-Path $ini)) { Write-Host 'Done.' -ForegroundColor Green; return }
if (-not (Test-Path $ini)) {
    Write-Host "ETABS.ini not found. Add the plugin by hand: Tools > Add/Show Plugins > Browse > $path" -ForegroundColor Yellow
    return
}

# Rewrite only the [PlugIn] section; other plugins in it are kept.
$lines = [IO.File]::ReadAllLines($ini)
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].Trim() -eq '[PlugIn]') { $start = $i; break } }
if ($start -lt 0) { $lines += @('', '[PlugIn]', ' NumberPlugIns=0'); $start = $lines.Count - 2 }
$end = $start + 1
while ($end -lt $lines.Count -and -not $lines[$end].Trim().StartsWith('[')) { $end++ }

$plugins = @(); $current = $null
foreach ($l in $lines[($start + 1)..($end - 1)]) {
    if ($l.Trim() -eq '' -or $l -match '^\s*NumberPlugIns=') { continue }
    if ($l -match '^\s*PlugInName=(.*)$') { $current = @{ Name = $Matches[1].Trim(); Lines = @() }; $plugins += $current }
    if ($current) { $current.Lines += $l }
}
$plugins = @($plugins | Where-Object { $_.Name -ne $name })
if (-not $Uninstall -and -not $inSettings) { $plugins += @{ Name = $name; Lines = @(" PlugInName=$name", " PlugInMenuText=$menu", " PlugInPath=$path") } }

$section = @('[PlugIn]', " NumberPlugIns=$($plugins.Count)") + @($plugins | ForEach-Object { $_.Lines }) + ''
$before = @(if ($start -gt 0) { $lines[0..($start - 1)] })
$after  = @(if ($end -lt $lines.Count) { $lines[$end..($lines.Count - 1)] })
Copy-Item $ini "$ini.ezflow-backup" -Force
[IO.File]::WriteAllLines($ini, [string[]]($before + $section + $after))

if ($Uninstall) { Write-Host 'Removed.' -ForegroundColor Green }
else { Write-Host "Installed. In ETABS 21: Tools > $menu" -ForegroundColor Green }
