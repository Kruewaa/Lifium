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
$outputDirectory = Join-Path $PSScriptRoot 'bin'
$outputPath = Join-Path $outputDirectory 'Lifium.exe'
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null

& $compilerPath /nologo /target:winexe /platform:anycpu /optimize+ /debug- /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/resource:$guidePath,Lifium.GuideHourlyCaps" "/resource:$awakeningPath,Lifium.AwakeningGuide" "/out:$outputPath" $sourcePaths
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE."
}
Write-Output 'Build complete: bin\Lifium.exe'
