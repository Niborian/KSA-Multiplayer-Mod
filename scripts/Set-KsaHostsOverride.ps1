[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Hostname,

    [Parameter(Mandatory)]
    [string]$ServerAddress
)

$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
$isAdministrator = $principal.IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdministrator) {
    $arguments = @(
        '-NoProfile',
        '-ExecutionPolicy', 'Bypass',
        '-File', "`"$PSCommandPath`"",
        '-Hostname', "`"$Hostname`"",
        '-ServerAddress', "`"$ServerAddress`""
    )
    $process = Start-Process powershell.exe -Verb RunAs -Wait -PassThru `
        -ArgumentList $arguments
    exit $process.ExitCode
}

$hostsPath = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$marker = '# KSA Multiplayer local server'
$lines = @(Get-Content -LiteralPath $hostsPath)
$filtered = @(
    $lines | Where-Object {
        $_ -notmatch [regex]::Escape($marker) -and
        $_ -notmatch ("(?i)^\s*\S+\s+" + [regex]::Escape($Hostname) + "(\s|$)")
    }
)
$filtered += "$ServerAddress`t$Hostname`t$marker"
$filtered | Set-Content -LiteralPath $hostsPath -Encoding ASCII
Clear-DnsClientCache

Write-Host "$Hostname now resolves locally to $ServerAddress"
