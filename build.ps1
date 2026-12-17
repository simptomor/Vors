param([string]$OutputPath = (Join-Path $PSScriptRoot 'Vors.exe'), [switch]$TestWidgets)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$source = Join-Path $PSScriptRoot 'src'
$output = [IO.Path]::GetFullPath($OutputPath)

if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'The .NET Framework C# compiler was not found.'
}

$references = @(
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $wpf 'WindowsFormsIntegration.dll'),
    (Join-Path $framework 'System.Xaml.dll'),
    (Join-Path $framework 'System.Drawing.dll'),
    (Join-Path $framework 'System.Windows.Forms.dll'),
    (Join-Path $framework 'System.Management.dll'),
    (Join-Path $framework 'System.Security.dll'),
    (Join-Path $framework 'System.Web.Extensions.dll')
)
$target = '/target:winexe'
if ($TestWidgets) {
    $target = '/target:exe'
    $output = Join-Path ([IO.Path]::GetTempPath()) ("VorsTests-" + [guid]::NewGuid().ToString("N") + ".exe")
}
$arguments = @(
    '/nologo', $target, '/optimize+', '/warnaserror+', '/codepage:65001',
    "/out:$output",
    "/win32manifest:$source\Vors.manifest",
    "/win32icon:$source\Vors.ico",
    "/resource:$source\Vors.ico,Vors.ico",
    "/resource:$source\Theme.xaml,Vors.Theme.xaml",
    "/resource:$source\Widgets\Currencies.txt,Vors.Currencies.txt",
    "/resource:$PSScriptRoot\THIRD-PARTY-NOTICES.txt,Vors.Notices.txt"
)
if ($TestWidgets) { $arguments += '/main:Vors.MainWindow', "$PSScriptRoot\tests\WidgetTests.cs" }
$arguments += $references | ForEach-Object { "/reference:$_" }
$arguments += Get-ChildItem -LiteralPath $source -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName }
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
if ($TestWidgets) {
    try {
        & $output "$PSScriptRoot\docs"
        if ($LASTEXITCODE -ne 0) { throw 'Widget tests failed.' }
    } finally { Remove-Item -LiteralPath $output }
} else { Write-Output $output }
