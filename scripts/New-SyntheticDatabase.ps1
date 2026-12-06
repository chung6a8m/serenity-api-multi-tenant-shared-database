[CmdletBinding()]
param(
    [ValidateRange(1, 65535)]
    [int] $Port = 1433
)

$ErrorActionPreference = 'Stop'
$server = "tcp:localhost,$Port"
$database = 'SapiManual_' + [guid]::NewGuid().ToString('N')

& sqlcmd.exe -S $server -d master -E -C -b -l 5 -X1 -Q "CREATE DATABASE [$database];"
if ($LASTEXITCODE -ne 0) {
    throw 'SQL Server could not create the synthetic database.'
}

$env:ConnectionStrings__Default__ConnectionString = "Server=$server;Database=$database;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
$env:ConnectionStrings__Default__ProviderName = 'Microsoft.Data.SqlClient'

Write-Output "Created $database on $server. Run the host migration command in this PowerShell session."
