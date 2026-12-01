# Signs a Dove release for Help > Check for updates. Run it on the maintainer's machine, never in CI:
# the private key must not go to GitHub.
#
#   powershell -ExecutionPolicy Bypass -File tools\sign-update.ps1 -Tag v0.7.21 [-Key <file>] [-KeyId 1] [-NoUpload]
#
# It downloads Dove.exe from the GitHub release, checks that its version matches the tag, writes
# dove-update.txt (version, size, SHA-256) and dove-update.sig (RSA-4096, SHA-256, PKCS#1 v1.5), verifies the
# signature with the public keys built into that same Dove.exe, and uploads both files to the release.
#
# -Key: the private key. A .dpapi file is decrypted with the current Windows user (Data Protection API);
#       a .xml file is read as is (the spare key, kept offline). Needs Windows PowerShell 5.1 and the gh CLI.
param(
  [Parameter(Mandatory = $true)][string]$Tag,
  [string]$Key,
  [string]$KeyId = "1",
  [switch]$NoUpload
)
$ErrorActionPreference = 'Stop'
if (-not $Key) { $Key = Join-Path $PSScriptRoot '..\..\Dove-privado\update-key-1.dpapi' }
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw "Run this with Windows PowerShell 5.1 (powershell.exe): it loads Dove.exe, a .NET Framework program." }
Add-Type -AssemblyName System.Security
$repo = 'afcmaster/DoveProject'
$work = Join-Path ([IO.Path]::GetTempPath()) ("dove-sign-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
  gh release download $Tag --repo $repo --pattern Dove.exe --dir $work
  if ($LASTEXITCODE -ne 0) { throw "Could not download Dove.exe from release $Tag." }
  $exe = Join-Path $work 'Dove.exe'
  $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
  if ("v$version" -ne $Tag) { throw "Dove.exe in $Tag reports version $version." }
  $bytes = [IO.File]::ReadAllBytes($exe)
  $sha = [Security.Cryptography.SHA256]::Create()
  $hash = -join ($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') })
  $manifest = "product=AFCMasterDove`nversion=$version`nfile=Dove.exe`nsize=$($bytes.Length)`nsha256=$hash`ndate=$((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd'))`n"
  $manBytes = [Text.Encoding]::UTF8.GetBytes($manifest)

  $keyPath = (Resolve-Path $Key).Path
  if ($keyPath.EndsWith('.dpapi')) {
    $xmlBytes = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyPath), [Text.Encoding]::UTF8.GetBytes('AFCMasterDove update key'), 'CurrentUser')
  } else { $xmlBytes = [IO.File]::ReadAllBytes($keyPath) }
  $cp = New-Object Security.Cryptography.CspParameters 24
  $cp.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey
  $rsa = New-Object Security.Cryptography.RSACryptoServiceProvider $cp
  $rsa.PersistKeyInCsp = $false
  $rsa.FromXmlString([Text.Encoding]::UTF8.GetString($xmlBytes))
  [Array]::Clear($xmlBytes, 0, $xmlBytes.Length)
  $sig = [Convert]::ToBase64String($rsa.SignData($manBytes, 'SHA256'))
  $rsa.Clear()
  $sigText = "key=$KeyId`nrsa-sha256=$sig`n"

  # Self-check with the verifier and the trusted keys built into this very Dove.exe.
  $asm = [Reflection.Assembly]::Load($bytes)
  $m = $asm.GetType('Dove.Updater').GetMethod('Verify').Invoke($null, @($manBytes, [Text.Encoding]::ASCII.GetBytes($sigText)))
  if ($m.Version -ne $version) { throw "Self-check failed." }

  $manPath = Join-Path $work 'dove-update.txt'; $sigPath = Join-Path $work 'dove-update.sig'
  [IO.File]::WriteAllBytes($manPath, $manBytes)
  [IO.File]::WriteAllText($sigPath, $sigText, (New-Object Text.ASCIIEncoding))
  "Signed $Tag with key ${KeyId}:"
  $manifest
  if ($NoUpload) {
    $out = Join-Path (Get-Location) "signed-$version"
    New-Item -ItemType Directory -Force $out | Out-Null
    Copy-Item $manPath, $sigPath $out
    "Not uploaded. Files in $out"
  } else {
    gh release upload $Tag $manPath $sigPath --repo $repo --clobber
    if ($LASTEXITCODE -ne 0) { throw "Upload failed." }
    "Uploaded dove-update.txt and dove-update.sig to $Tag."
  }
} finally {
  Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
