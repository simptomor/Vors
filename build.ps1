param([string]$OutputPath = (Join-Path $PSScriptRoot 'Vors.exe'))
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
$arguments = @(
    '/nologo', '/target:winexe', '/optimize+', '/warnaserror+', '/codepage:65001',
    "/out:$output",
    "/win32manifest:$source\Vors.manifest",
    "/win32icon:$source\Vors.ico",
    "/resource:$source\Vors.ico,Vors.ico",
    "/resource:$source\Theme.xaml,Vors.Theme.xaml"
)
$arguments += $references | ForEach-Object { "/reference:$_" }
$arguments += Get-ChildItem -LiteralPath $source -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName }
& $compiler $arguments
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
Write-Output $output
