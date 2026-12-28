# Offline regression checks against the compiled launcher. No game or user settings needed.
param([string]$Launcher = (Join-Path $PSScriptRoot '../../exports/launcher/RedOtter.exe'))
$ErrorActionPreference = 'Stop'
$type = [Reflection.Assembly]::LoadFrom((Resolve-Path $Launcher).Path).GetType('OptScalerNR.Launcher.CameraFilterFiles', $true)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$parse = $type.GetMethod('Parse', $flags)
$encode = $type.GetMethod('Encode', $flags)
$append = $type.GetMethod('Append', $flags)
$analyze = $type.GetMethod('Analyze', $flags)
function Assert-Rejected([scriptblock]$Action) {
    try { & $Action } catch {
        if ($_.Exception.GetBaseException() -is [IO.IOException] -or
            $_.Exception.GetBaseException() -is [IO.InvalidDataException]) { return }
        throw
    }
    throw 'Expected rejection'
}

$dir = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))))
try {
    $path = [IO.Path]::Combine($dir.FullName,'presets.ini')
    $source = "[Preset]`nName=Blue`nExposure=1.25`nContrast=1`n"
    $row = $parse.Invoke($null, @($source))[0]
    $encoded = $encode.Invoke($null, @($row))
    if ($parse.Invoke($null, @($encoded))[0]['Exposure'] -ne '1.25') { throw 'Round trip failed' }
    foreach ($invalid in @('MZ6:example', "[DLSSNR]`nExposure=1", ($source+"Contrast=2"), ($source+"Gamma=NaN"), ($source+"Sharpen=9"))) {
        Assert-Rejected { $parse.Invoke($null, @($invalid)) }
    }
    $append.Invoke($null, @($path,'',$row))
    $first = [IO.File]::ReadAllText($path)
    Assert-Rejected { $append.Invoke($null, @($path,$first,$row)) }
    $row['Name'] = 'Other'
    Assert-Rejected { $append.Invoke($null, @($path,'',$row)) }
    $append.Invoke($null, @($path,$first,$row))
    $backup = Get-ChildItem -LiteralPath $dir.FullName -Filter '*.bak'
    if ([IO.File]::ReadAllText($backup.FullName) -ne $first) { throw 'Backup mismatch' }
    $report = @"
CameraFilters 5.0.1 feedback-v1
exe=private.exe
begin backend_state=2
end backend_state=2
presents=1 unknown=0 dropped=0 rows=2
b000 draw 12345678 2 4 4 37
b000 indexed 12345678 2 4 4 13
created_ps 23456789 1
"@
    $known = New-Object 'System.Collections.Generic.HashSet[string]'
    [void]$known.Add('12345678')
    $result = $analyze.Invoke($null, @($report,$false,$known.PSObject.BaseObject))
    if (!$result.Contains('12345678  50 *') -or !$result.Contains('Created only 1') -or $result.Contains('private.exe')) { throw 'Analysis mismatch' }
    Assert-Rejected { $analyze.Invoke($null, @($source,$false,$null)) }
    Write-Output 'CameraFilters tools PASS'
} finally {
    Get-ChildItem -LiteralPath $dir.FullName -File | Remove-Item
    Remove-Item -LiteralPath $dir.FullName
}
