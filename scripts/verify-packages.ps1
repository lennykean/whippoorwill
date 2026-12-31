param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $Artifacts,
    [string] $AppDir = 'publish',
    [switch] $ToolOnly
)

$ErrorActionPreference = 'Stop'
$Artifacts = Resolve-Path $Artifacts
$work = Join-Path ([IO.Path]::GetTempPath()) "whippoorwill-verify-$([Guid]::NewGuid())"
New-Item $work -ItemType Directory | Out-Null

function Assert-Version([string] $Command) {
    $actual = & $Command version
    if ($LASTEXITCODE -or $actual -ne $Version) {
        throw "$Command printed version '$actual' instead of '$Version'."
    }
}

function Invoke-Installer([string] $Action, [string] $Msi) {
    $log = Join-Path $work 'installer.log'
    $installer = Start-Process msiexec -ArgumentList $Action, "`"$Msi`"", '/qn', '/norestart', '/l*v', "`"$log`"" -PassThru
    $installer.WaitForExit()

    if ($installer.ExitCode -notin 0, 3010) {
        Get-Content $log -Tail 80 | Write-Host
        throw "The installer failed with $($installer.ExitCode) for $Action."
    }
}

function Test-UserPath([string] $Folder) {
    $path = [Environment]::GetEnvironmentVariable('PATH', 'User') -split ';'
    return ($path | ForEach-Object { $_.TrimEnd('\') }) -contains $Folder
}

try {
    $config = Join-Path $work 'nuget.config'
    "<configuration><packageSources><clear /><add key='local' value='$Artifacts/packages' /></packageSources></configuration>" |
        Set-Content $config
    $env:NUGET_PACKAGES = Join-Path $work 'packages'
    dotnet tool install Whippoorwill --version $Version --tool-path "$work/tool" --configfile $config
    if ($LASTEXITCODE) {
        throw 'The .NET tool was not installed.'
    }

    Assert-Version "$work/tool/whip.cmd"

    $actual = dnx "Whippoorwill@$Version" --yes --configfile $config version
    if ($LASTEXITCODE -or $actual -ne $Version) {
        throw "dnx printed version '$actual' instead of '$Version'."
    }

    if ($ToolOnly) {
        return
    }

    $msi = Join-Path $Artifacts 'whippoorwill-win-x64.msi'
    $folder = Join-Path $env:LOCALAPPDATA 'Programs\Whippoorwill'
    Invoke-Installer '/i' $msi
    Assert-Version "$folder/whip.exe"
    if (-not (Test-UserPath $folder)) {
        throw "The installer did not add $folder to the PATH."
    }

    $newer = Join-Path $work 'newer'
    dotnet build "$PSScriptRoot/../src/Whippoorwill.Installer" --no-incremental -c Release -o $newer `
        "-p:Version=$([int]$Version.Split('.')[0] + 1).0.0" "-p:AppDir=$(Resolve-Path $AppDir)"
    if ($LASTEXITCODE) {
        throw 'The installer for the upgrade was not built.'
    }

    $start = [Diagnostics.ProcessStartInfo]::new("$folder/whip.exe", 'mcp')
    $start.RedirectStandardInput = $true
    $server = [Diagnostics.Process]::Start($start)
    try {
        $msi = Join-Path $newer 'whippoorwill-win-x64.msi'
        Invoke-Installer '/i' $msi
        Assert-Version "$folder/whip.exe"
    }
    finally {
        $server.StandardInput.Close()
        $server.WaitForExit()
    }

    Invoke-Installer '/x' $msi
    if ((Test-Path "$folder/whip.exe") -or (Test-UserPath $folder)) {
        throw 'The installer left files or its PATH entry behind.'
    }
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction Ignore
}

Write-Host "The packages of $Version work."
