param(
    [switch]$InstalarAccesos
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$fx   = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpf  = "$fx\WPF"
$csc  = "$fx\csc.exe"

if (-not (Test-Path $csc)) {
    Write-Error "No se encontró el compilador C# de .NET Framework en $csc"
    exit 1
}

Write-Host "Compilando ADB Wireless Transfer (InstaladorAPKWiFi.exe)..." -ForegroundColor Cyan
$wifiCs  = Join-Path $root "InstaladorAPKWiFi.cs"
$wifiIco = Join-Path $root "app_icon.ico"
$wifiExe = Join-Path $root "InstaladorAPKWiFi.exe"

& $csc /nologo /target:winexe /optimize+ /utf8output `
    /win32icon:"$wifiIco" `
    /r:"$wpf\PresentationFramework.dll" `
    /r:"$wpf\PresentationCore.dll" `
    /r:"$wpf\WindowsBase.dll" `
    /r:"$fx\System.Xaml.dll" `
    /r:"$fx\System.Windows.Forms.dll" `
    /out:"$wifiExe" "$wifiCs"

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "OK: $wifiExe" -ForegroundColor Green

Write-Host "Compilando Compilador APK (CompiladorAPK\CompiladorAPK.exe)..." -ForegroundColor Cyan
$compDir = Join-Path $root "CompiladorAPK"
$compCs  = Join-Path $compDir "CompiladorAPK.cs"
$compIco = Join-Path $compDir "compilador_icon.ico"
$compExe = Join-Path $compDir "CompiladorAPK.exe"

& $csc /nologo /target:winexe /optimize+ /utf8output `
    /win32icon:"$compIco" `
    /r:"$wpf\PresentationFramework.dll" `
    /r:"$wpf\PresentationCore.dll" `
    /r:"$wpf\WindowsBase.dll" `
    /r:"$fx\System.Xaml.dll" `
    /r:"$fx\System.Windows.Forms.dll" `
    /out:"$compExe" "$compCs"

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "OK: $compExe" -ForegroundColor Green

if ($InstalarAccesos) {
    $wsh = New-Object -ComObject WScript.Shell
    $shortcuts = @(
        @{ Path = (Join-Path ([Environment]::GetFolderPath('Desktop'))  "ADB Wireless Transfer.lnk"); Target = $wifiExe; Dir = $root;    Desc = "Instalar archivos APK en Android por Wi-Fi" },
        @{ Path = (Join-Path ([Environment]::GetFolderPath('Programs')) "ADB Wireless Transfer.lnk"); Target = $wifiExe; Dir = $root;    Desc = "Instalar archivos APK en Android por Wi-Fi" },
        @{ Path = (Join-Path ([Environment]::GetFolderPath('SendTo'))   "ADB Wireless Transfer.lnk"); Target = $wifiExe; Dir = $root;    Desc = "Enviar e instalar APK por Wi-Fi" },
        @{ Path = (Join-Path ([Environment]::GetFolderPath('Desktop'))  "Compilador APK.lnk");        Target = $compExe; Dir = $compDir; Desc = "Compilar APK de Android con Gradle" },
        @{ Path = (Join-Path ([Environment]::GetFolderPath('Programs')) "Compilador APK.lnk");        Target = $compExe; Dir = $compDir; Desc = "Compilar APK de Android con Gradle" }
    )
    foreach ($item in $shortcuts) {
        $sc = $wsh.CreateShortcut($item.Path)
        $sc.TargetPath = $item.Target
        $sc.WorkingDirectory = $item.Dir
        $sc.IconLocation = "$($item.Target),0"
        $sc.Description = $item.Desc
        $sc.Save()
    }
    Write-Host "Accesos directos creados en Escritorio, Menú Inicio y Enviar a." -ForegroundColor Green
}
