# Builds PingRoster.exe as a single self-contained portable executable
# using the built-in .NET Framework 4.x C# compiler (no Visual Studio required).
$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Src = Join-Path $Root "src"
$OutExe = Join-Path $Root "PingRoster.exe"

$FxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$Csc = Join-Path $FxDir "csc.exe"
$WpfDir = Join-Path $FxDir "WPF"

if (-not (Test-Path $Csc)) {
    throw "csc.exe not found: $Csc"
}

$argsList = @(
    "/nologo"
    "/target:winexe"
    "/platform:anycpu"
    "/optimize+"
    "/utf8output"
    "/out:$OutExe"
    "/win32icon:$Src\app.ico"
    "/win32manifest:$Src\app.manifest"
    "/resource:$Src\MainWindow.xaml,MainWindow.xaml"
    "/resource:$Src\app.ico,app.ico"
    "/reference:$FxDir\System.dll"
    "/reference:$FxDir\System.Core.dll"
    "/reference:$FxDir\System.Xaml.dll"
    "/reference:$WpfDir\WindowsBase.dll"
    "/reference:$WpfDir\PresentationCore.dll"
    "/reference:$WpfDir\PresentationFramework.dll"
    "$Src\Program.cs"
    "$Src\IpParser.cs"
    "$Src\PingResultItem.cs"
    "$Src\NetworkScanner.cs"
    "$Src\MainWindowController.cs"
)

& $Csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (exit code: $LASTEXITCODE)"
}

$item = Get-Item $OutExe
Write-Host ("Build succeeded: {0} ({1:N0} KB)" -f $item.FullName, ($item.Length / 1024.0))
