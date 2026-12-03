$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -like "*Phynex Technologies*" } | Select-Object -First 1
if (-not $cert) {
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -like "*Phynex*" } | Select-Object -First 1
}
if ($cert) {
    if (Test-Path "dist\standalone\HyperDesk.exe") {
        Set-AuthenticodeSignature -Certificate $cert -FilePath "dist\standalone\HyperDesk.exe"
    }
    if (Test-Path "dist\standalone\HyperDesk.dll") {
        Set-AuthenticodeSignature -Certificate $cert -FilePath "dist\standalone\HyperDesk.dll"
    }
    Write-Host "Signed binaries with $($cert.Subject)"
} else {
    Write-Warning "No Phynex certificate found in Cert:\CurrentUser\My"
}
