#Requires -Version 5.1
[CmdletBinding()]
param(
    [switch]$SrtOnly,
    [switch]$CheckOnly,
    [ValidateSet('huggingface.co', 'hf-mirror.com')]
    [string]$ModelHost = 'huggingface.co'
)

$ErrorActionPreference = 'Stop'
$downloads = Join-Path $PSScriptRoot 'build\downloads'
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Test-AssetHash([string]$File, [string]$Sha256) {
    if (-not (Test-Path -LiteralPath $File -PathType Leaf)) { return $false }
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Sha256) {
        throw "SHA-256 mismatch. Move the unexpected file aside before retrying: $File"
    }
    return $true
}

function Get-VerifiedAsset([string]$Url, [string]$File, [string]$Sha256) {
    if (Test-AssetHash $File $Sha256) { return }
    if ($CheckOnly) { throw "Missing: $File" }
    $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $File)
    Write-Host "Downloading $(Split-Path -Leaf $File)"
    & curl.exe --fail --location --proto '=https' --connect-timeout 20 --retry 2 --continue-at - --output "$File.part" $Url
    if ($LASTEXITCODE -ne 0) { throw "Download failed. Retry to resume: $Url" }
    if (Test-AssetHash "$File.part" $Sha256) {
        [IO.File]::Move("$File.part", $File)
    } else { throw "Missing download: $File.part" }
}

function Install-VerifiedTools([string]$Name, [string]$Url, [string]$Sha256, $Files) {
    $missing = @($Files | Where-Object {
        -not (Test-AssetHash (Join-Path $PSScriptRoot $_.Path) $_.SHA256)
    })
    if ($missing.Count -eq 0) { return }
    if ($CheckOnly) { throw "Missing: $($missing.Path -join ', ')" }
    $archive = Join-Path $downloads $Name
    Get-VerifiedAsset $Url $archive $Sha256
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($file in $missing) {
            $target = Join-Path $PSScriptRoot $file.Path
            $leaf = Split-Path -Leaf $target
            $pattern = if ($leaf -eq 'ffmpeg.exe') { 'ffmpeg-win-x86_64-*.exe' } else { $leaf }
            $entries = @($zip.Entries | Where-Object { $_.Name -like $pattern })
            if ($entries.Count -ne 1) { throw "Expected one $pattern in $archive" }
            $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0], $target)
            $null = Test-AssetHash $target $file.SHA256
        }
    } finally { $zip.Dispose() }
}

$tools = Import-Csv -LiteralPath (Join-Path $PSScriptRoot 'runtime\checksums.csv')
$llama = $tools | Where-Object { $_.Path -like 'runtime\llama\*' }
$ffmpeg = $tools | Where-Object { $_.Path -eq 'runtime\ffmpeg.exe' }
if (-not $llama -or -not $ffmpeg) { throw 'Incomplete runtime/checksums.csv' }
Install-VerifiedTools 'llama-b13435-bin-win-vulkan-x64.zip' 'https://github.com/ggml-org/llama.cpp/releases/download/b13435/llama-b13435-bin-win-vulkan-x64.zip' '3944d9c22ea564b768eff65086dd701686912b9d4c4f88306dff6fe9c35fffc4' $llama
Get-VerifiedAsset "https://$ModelHost/tencent/HY-MT1.5-1.8B-GGUF/resolve/main/HY-MT1.5-1.8B-Q4_K_M.gguf" (Join-Path $PSScriptRoot 'models\HY-MT1.5-1.8B-Q4_K_M.gguf') '4383ac0c3c8e476de98ff979c2a3f069f8c4fb385e7860cf2d28da896cc477c7'

if (-not $SrtOnly) {
    Install-VerifiedTools 'imageio_ffmpeg-0.8.2-py3-none-win_amd64.whl' 'https://files.pythonhosted.org/packages/d9/07/73b19acba7237928a8199c5526d9370b842bf51db457c4cbe835d7d2b9cd/imageio_ffmpeg-0.8.2-py3-none-win_amd64.whl' 'c5d528e1daa9c17c71d7a600c31e1a0983ca739a20dd014159b2b7431b0b1ea7' $ffmpeg
    Get-VerifiedAsset "https://$ModelHost/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo-q5_0.bin" (Join-Path $PSScriptRoot 'models\ggml-large-v3-turbo-q5_0.bin') '394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2'
    Write-Host 'For video input, PotPlayer must also provide Module\Whisper\Vulkan\main64.exe or Module\Whisper\CPU\main64.exe.'
}
Write-Host 'Local tools and models verified.'
