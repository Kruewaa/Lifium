param(
    [string]$SigningCertificateThumbprint,
    [switch]$PublishDownload
)
$ErrorActionPreference = 'Stop'

$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compilerPath)) {
    $compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compilerPath)) {
    throw 'The .NET Framework C# compiler was not found.'
}

$sourceDirectory = Join-Path $PSScriptRoot 'src'
$sourcePaths = @(Get-ChildItem -LiteralPath $sourceDirectory -Filter '*.cs' -File | Select-Object -ExpandProperty FullName)
$guidePath = Join-Path $PSScriptRoot 'assets\hourly-caps.png'
$awakeningPath = Join-Path $PSScriptRoot 'assets\awakening-guide.png'
$iconPath = Join-Path $PSScriptRoot 'assets\Lifium.ico'
$manifestPath = Join-Path $sourceDirectory 'app.manifest'
$outputDirectory = Join-Path $PSScriptRoot 'bin'
$outputPath = Join-Path $outputDirectory 'Lifium.exe'
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

& $compilerPath /nologo /target:winexe /platform:anycpu /optimize+ /debug- /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/win32icon:$iconPath" "/win32manifest:$manifestPath" "/resource:$iconPath,Lifium.AppIcon" "/resource:$guidePath,Lifium.GuideHourlyCaps" "/resource:$awakeningPath,Lifium.AwakeningGuide" "/out:$outputPath" $sourcePaths
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}
if ($SigningCertificateThumbprint) {
    $thumbprint = $SigningCertificateThumbprint.Replace(' ', '')
    if ($thumbprint -notmatch '^[0-9a-fA-F]{40}$') { throw 'Supply the SHA-1 thumbprint of your code-signing certificate.' }
    $certificate = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
        Where-Object { $_.Thumbprint -eq $thumbprint } | Select-Object -First 1
    if (-not $certificate -or -not $certificate.HasPrivateKey) { throw 'The selected code-signing certificate and private key are not available in CurrentUser/My.' }
    if ($certificate.NotBefore -gt (Get-Date) -or $certificate.NotAfter -lt (Get-Date)) { throw 'The selected certificate is not currently valid.' }
    # Only the final EXE is signed. Never create or install a self-signed root.
    $signature = Set-AuthenticodeSignature -LiteralPath $outputPath -Certificate $certificate -HashAlgorithm SHA256 -IncludeChain NotRoot -TimestampServer 'http://timestamp.digicert.com'
    $verified = Get-AuthenticodeSignature -LiteralPath $outputPath
    if ($signature.Status -ne 'Valid' -or $verified.Status -ne 'Valid' -or -not $verified.TimeStamperCertificate) {
        throw 'A trusted, timestamped Authenticode signature could not be verified. The download was not updated.'
    }
    Write-Output 'Trusted Authenticode signature and timestamp verified.'
} else {
    Write-Warning 'This build is unsigned. A trusted code-signing certificate is required to identify a verified publisher; Windows reputation warnings may still appear.'
}
if ($PublishDownload) {
    $downloadDirectory = Join-Path $PSScriptRoot 'downloads'
    New-Item -ItemType Directory -Path $downloadDirectory -Force | Out-Null
    $downloadPath = Join-Path $downloadDirectory 'Lifium.exe'
    Copy-Item -LiteralPath $outputPath -Destination $downloadPath -Force
    $hash = (Get-FileHash -LiteralPath $downloadPath -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath (Join-Path $downloadDirectory 'Lifium.exe.sha256') -Value ($hash + '  Lifium.exe') -Encoding Ascii
    Write-Output 'Updated downloads\Lifium.exe and its SHA-256 checksum.'
}
Write-Output 'Build complete: bin\Lifium.exe'
