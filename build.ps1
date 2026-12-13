$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'CloudTide.FairyInput.exe'
$speech = Get-ChildItem (Join-Path $env:SystemRoot 'Microsoft.NET\assembly\GAC_MSIL\System.Speech') -Filter 'System.Speech.dll' -Recurse | Select-Object -First 1
if (-not $speech) { throw 'System.Speech.dll is missing. Install .NET Framework 4.8.' }
$sourceDir = Join-Path $PSScriptRoot 'src'
$files = @('Program.cs','FairyInput.cs','Appearance.cs','Illustrations.cs','Preferences.cs','Conversation.cs','WallpaperInput.cs','InputEndpoint.cs','Settings.cs','Provider.cs','Audio.cs','Microphone.cs') | ForEach-Object { Join-Path $sourceDir $_ }
$files += Join-Path $sourceDir 'CosyVoice.cs'
$files += Join-Path $sourceDir 'Playback.cs'
$files += Join-Path $sourceDir 'WebSearch.cs'
$files += Join-Path $sourceDir 'SearchTool.cs'
$files += Join-Path $sourceDir 'ApiRequest.cs'
$files += Join-Path $sourceDir 'MemoryBook.cs'
$files += Join-Path $sourceDir 'MemoryTools.cs'
$files += Join-Path $sourceDir 'FunctionCalls.cs'
$files += Join-Path $sourceDir 'DesktopStartup.cs'
$files += Join-Path $sourceDir 'Pairing.cs'
$files += Join-Path $sourceDir 'Personal.cs'
$worker = Join-Path $sourceDir 'fairy_cosy.py'
$references = @('/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Security.dll',
                '/reference:System.Web.Extensions.dll','/reference:System.Net.Http.dll',"/reference:$($speech.FullName)")
$eye = (Resolve-Path (Join-Path $PSScriptRoot 'assets\fairy-icon.png')).Path
$workshop = (Resolve-Path (Join-Path $PSScriptRoot 'assets\workshop-desk-1920x1080.png')).Path
# Keep the UI assets inside the executable, including all shell icon sizes.
Add-Type -AssemblyName System.Drawing
$icon = Join-Path ([IO.Path]::GetTempPath()) ("ct003-" + [Guid]::NewGuid().ToString('N') + '.ico')
try {
    $source = [Drawing.Image]::FromFile($eye)
    $sizes = 16,24,32,48,64,128,256
    $writer = [IO.BinaryWriter]::new([IO.File]::Open($icon,[IO.FileMode]::CreateNew))
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        $frames = [Collections.Generic.List[byte[]]]::new()
        foreach ($size in $sizes) {
            $bitmap = [Drawing.Bitmap]::new($size,$size)
            $stream = [IO.MemoryStream]::new()
            $painter = [Drawing.Graphics]::FromImage($bitmap)
            try {
                $painter.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $painter.DrawImage($source,[Drawing.Rectangle]::new(0,0,$size,$size),[Drawing.Rectangle]::new(57,57,552,552),[Drawing.GraphicsUnit]::Pixel)
                $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
                $frames.Add($stream.ToArray())
                $writer.Write([byte]($size % 256))
                $writer.Write([byte]($size % 256))
                $writer.Write([uint16]0)
                $writer.Write([uint16]1)
                $writer.Write([uint16]32)
                $writer.Write([int]$stream.Length)
                $writer.Write([int]$offset)
                $offset += $stream.Length
            } finally {
                $painter.Dispose()
                $bitmap.Dispose()
                $stream.Dispose()
            }
        }
        foreach ($frame in $frames) { $writer.Write($frame) }
    } finally {
        $writer.Dispose()
        $source.Dispose()
    }
    & $compiler /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ $references "/win32icon:$icon" "/resource:$eye,Eye" "/resource:$workshop,Workshop" "/resource:$worker,Fairy.Cosy" "/out:$output" $files
    if ($LASTEXITCODE -ne 0) { throw 'Failed to build the CT-003 input extension.' }
} finally {
    if (Test-Path -LiteralPath $icon) { Remove-Item -LiteralPath $icon -Force }
}
Get-FileHash -LiteralPath $output -Algorithm SHA256
