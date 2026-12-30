# Builds the application and puts the ZIP in artifacts/release. The tests have their own run, tests.yml.
param([Parameter(Mandatory)][ValidateSet('win-x64')][string]$Runtime)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location "$PSScriptRoot/.."

python -IB scripts/privacy.py
python -IB scripts/packages.py artifacts/feed
python -IB scripts/build.py artifacts/feed
